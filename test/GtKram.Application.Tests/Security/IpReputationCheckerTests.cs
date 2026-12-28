using System.Net;
using DnsClient;
using DnsClient.Protocol;
using GtKram.Infrastructure.Security;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace GtKram.Application.Tests.Security;

[TestClass]
public sealed class IpReputationCheckerTests
{
    private static readonly IPAddress _address = IPAddress.Parse("203.0.113.5");

    private MemoryCache _memoryCache = null!;
    private ILookupClient _lookupClient = null!;
    private IpReputationChecker _sut = null!;

    [TestInitialize]
    public void Init()
    {
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _lookupClient = Substitute.For<ILookupClient>();
        _sut = new IpReputationChecker(
            NullLogger<IpReputationChecker>.Instance,
            _memoryCache,
            _lookupClient,
            new IpReputationCheckerOptions
            {
                Servers = ["first.test", "second.test"],
                ErrorCacheDuration = TimeSpan.FromMinutes(2)
            });
    }

    [TestCleanup]
    public void Cleanup()
    {
        _memoryCache.Dispose();
    }

    [TestMethod]
    public async Task IsListed_WithLoopback_ReturnsFalseWithoutLookup()
    {
        var result = await _sut.IsListed(IPAddress.Loopback, CancellationToken.None);

        result.ShouldBeFalse();
        await _lookupClient.DidNotReceive().QueryAsync(
            Arg.Any<string>(), Arg.Any<QueryType>(), Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListed_WhenListed_ReturnsTrue()
    {
        var query = "5.113.0.203.first.test";
        var record = new ARecord(
            new ResourceRecordInfo(query, ResourceRecordType.A, QueryClass.IN, 60, 4),
            IPAddress.Parse("127.0.0.2"));
        var response = Substitute.For<IDnsQueryResponse>();
        response.HasError.Returns(false);
        response.Answers.Returns(new List<DnsResourceRecord> { record });
        _lookupClient.QueryAsync(query, QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response));

        var result = await _sut.IsListed(_address, CancellationToken.None);

        result.ShouldBeTrue();
        await _lookupClient.Received(1).QueryAsync(
            query, QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListed_WhenFirstServerFails_TriesNextServerAndCachesError()
    {
        _lookupClient.QueryAsync("5.113.0.203.first.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(new TimeoutException("timeout")));
        _lookupClient.QueryAsync("5.113.0.203.second.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(new DnsResponseException(DnsResponseCode.ServerFailure, "servfail")));

        var first = await _sut.IsListed(_address, CancellationToken.None);
        var second = await _sut.IsListed(_address, CancellationToken.None);

        first.ShouldBeFalse();
        second.ShouldBeFalse();
        await _lookupClient.Received(1).QueryAsync(
            "5.113.0.203.first.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
        await _lookupClient.Received(1).QueryAsync(
            "5.113.0.203.second.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListed_WhenNotExistentDomain_CachesCleanResult()
    {
        _lookupClient.QueryAsync(Arg.Any<string>(), QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(
                new DnsResponseException(DnsResponseCode.NotExistentDomain, "not listed")));

        var first = await _sut.IsListed(_address, CancellationToken.None);
        var second = await _sut.IsListed(_address, CancellationToken.None);

        first.ShouldBeFalse();
        second.ShouldBeFalse();
        await _lookupClient.Received(1).QueryAsync(
            "5.113.0.203.first.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
        await _lookupClient.Received(1).QueryAsync(
            "5.113.0.203.second.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListed_PassesCancellationTokenToLookup()
    {
        using var cts = new CancellationTokenSource();
        CancellationToken? capturedToken = null;
        _lookupClient.QueryAsync(Arg.Any<string>(), QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                capturedToken = ci.ArgAt<CancellationToken>(3);
                return Task.FromException<IDnsQueryResponse>(new TimeoutException());
            });

        await _sut.IsListed(_address, cts.Token);

        capturedToken.ShouldBe(cts.Token);
    }

    [TestMethod]
    public async Task IsListed_WithCanceledToken_ThrowsAndDoesNotCache()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(
            () => _sut.IsListed(_address, cts.Token));

        await _lookupClient.DidNotReceive().QueryAsync(
            Arg.Any<string>(), Arg.Any<QueryType>(), Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());

        _lookupClient.QueryAsync(Arg.Any<string>(), QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(
                new DnsResponseException(DnsResponseCode.NotExistentDomain, "not listed")));

        var result = await _sut.IsListed(_address, CancellationToken.None);

        result.ShouldBeFalse();
        await _lookupClient.Received(1).QueryAsync(
            "5.113.0.203.first.test", QueryType.A, Arg.Any<QueryClass>(), CancellationToken.None);
    }

    [TestMethod]
    public async Task IsListedMx_WhenLookupFails_ReturnsFalseAndCachesError()
    {
        _lookupClient.QueryAsync("example.test", QueryType.MX, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IDnsQueryResponse>(new TimeoutException()));

        var first = await _sut.IsListedMx("example.test", CancellationToken.None);
        var second = await _sut.IsListedMx("example.test", CancellationToken.None);

        first.ShouldBeFalse();
        second.ShouldBeFalse();
        await _lookupClient.Received(1).QueryAsync(
            "example.test", QueryType.MX, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListedMx_WithCanceledToken_ThrowsWithoutLookup()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(
            () => _sut.IsListedMx("example.test", cts.Token));

        await _lookupClient.DidNotReceive().QueryAsync(
            Arg.Any<string>(), Arg.Any<QueryType>(), Arg.Any<QueryClass>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task IsListedMx_WhenMxHostIsListed_ReturnsTrueAndPassesToken()
    {
        using var cts = new CancellationTokenSource();

        var mxRecord = new MxRecord(
            new ResourceRecordInfo("example.test", ResourceRecordType.MX, QueryClass.IN, 60, 4),
            10,
            DnsString.Parse("mail.example.test"));
        var mxResponse = Substitute.For<IDnsQueryResponse>();
        mxResponse.HasError.Returns(false);
        mxResponse.Answers.Returns(new List<DnsResourceRecord> { mxRecord });
        _lookupClient.QueryAsync("example.test", QueryType.MX, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(mxResponse));

        var hostResponse = CreateAddressResponse("mail.example.test", QueryType.A, IPAddress.Parse("198.51.100.7"));
        _lookupClient.QueryAsync("mail.example.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(hostResponse));

        var hostAaaaResponse = Substitute.For<IDnsQueryResponse>();
        hostAaaaResponse.HasError.Returns(false);
        hostAaaaResponse.Answers.Returns(new List<DnsResourceRecord>());
        _lookupClient.QueryAsync("mail.example.test", QueryType.AAAA, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(hostAaaaResponse));

        var listedResponse = CreateAddressResponse("7.100.51.198.first.test", QueryType.A, IPAddress.Parse("127.0.0.2"));
        _lookupClient.QueryAsync("7.100.51.198.first.test", QueryType.A, Arg.Any<QueryClass>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(listedResponse));

        var result = await _sut.IsListedMx("example.test", cts.Token);

        result.ShouldBeTrue();
        await _lookupClient.Received(1).QueryAsync(
            "mail.example.test", QueryType.A, Arg.Any<QueryClass>(), cts.Token);
        await _lookupClient.Received(1).QueryAsync(
            "mail.example.test", QueryType.AAAA, Arg.Any<QueryClass>(), cts.Token);
        await _lookupClient.Received(1).QueryAsync(
            "7.100.51.198.first.test", QueryType.A, Arg.Any<QueryClass>(), cts.Token);
    }

    private static IDnsQueryResponse CreateAddressResponse(string query, QueryType queryType, IPAddress address)
    {
        var recordType = queryType == QueryType.A ? ResourceRecordType.A : ResourceRecordType.AAAA;
        DnsResourceRecord record = queryType == QueryType.A
            ? new ARecord(new ResourceRecordInfo(query, recordType, QueryClass.IN, 60, 4), address)
            : new AaaaRecord(new ResourceRecordInfo(query, recordType, QueryClass.IN, 60, 16), address);
        var response = Substitute.For<IDnsQueryResponse>();
        response.HasError.Returns(false);
        response.Answers.Returns(new List<DnsResourceRecord> { record });
        return response;
    }
}
