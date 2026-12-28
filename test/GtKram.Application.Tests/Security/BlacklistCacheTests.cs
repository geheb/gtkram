using System.Net;
using GtKram.Application.Tests.Fixtures;
using GtKram.Infrastructure.Security;
using Microsoft.Extensions.Caching.Memory;
using Shouldly;

namespace GtKram.Application.Tests.Security;

[TestClass]
public sealed class BlacklistCacheTests
{
    private static readonly IPAddress _address = IPAddress.Parse("203.0.113.5");
    private static readonly IPAddress _otherAddress = IPAddress.Parse("203.0.113.6");

    private TestTimeProvider _timeProvider = null!;
    private MemoryCache _memoryCache = null!;
    private BlacklistCache _sut = null!;
    private DateTimeOffset _start;

    [TestInitialize]
    public void Init()
    {
        _start = DateTimeOffset.UtcNow;
        _timeProvider = new TestTimeProvider { Now = _start };
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _sut = new BlacklistCache(_memoryCache, _timeProvider);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _memoryCache.Dispose();
    }

    [TestMethod]
    public void Get_UnknownAddress_ReturnsNull()
    {
        _sut.Get(_address).ShouldBeNull();
    }

    [TestMethod]
    public void Update_UnlistedAddress_StartsCounterAtOne()
    {
        _sut.Update(_address, false);

        var item = _sut.Get(_address);
        item.ShouldNotBeNull();
        item.Value.Count.ShouldBe(1u);
        item.Value.WindowStart.ShouldBe(_timeProvider.Now);
        item.Value.LastCall.ShouldBe(_timeProvider.Now);
        item.Value.IsSuspicious.ShouldBeFalse();
    }

    [TestMethod]
    public void Update_ListedAddress_StartsCounterAtFour()
    {
        _sut.Update(_address, true);

        var item = _sut.Get(_address);
        item.ShouldNotBeNull();
        item.Value.Count.ShouldBe(4u);
        item.Value.IsSuspicious.ShouldBeFalse();
    }

    [TestMethod]
    public void Update_WithinWindow_IncrementsCounter()
    {
        _sut.Update(_address, false);
        _timeProvider.Now = _timeProvider.Now.AddSeconds(10);

        _sut.Update(_address, true);

        var item = _sut.Get(_address);
        item.ShouldNotBeNull();
        item.Value.Count.ShouldBe(5u);
        item.Value.WindowStart.ShouldBe(_start);
        item.Value.LastCall.ShouldBe(_timeProvider.Now);
    }

    [TestMethod]
    public void Update_AfterWindow_ResetsCounter()
    {
        _sut.Update(_address, true);
        _timeProvider.Now = _timeProvider.Now.AddSeconds(61);

        _sut.Update(_address, false);

        var item = _sut.Get(_address);
        item.ShouldNotBeNull();
        item.Value.Count.ShouldBe(1u);
        item.Value.WindowStart.ShouldBe(_timeProvider.Now);
        item.Value.LastCall.ShouldBe(_timeProvider.Now);
    }

    [TestMethod]
    public void Update_AtWindowBoundary_DoesNotResetCounter()
    {
        _sut.Update(_address, false);
        _timeProvider.Now = _timeProvider.Now.AddSeconds(60);

        _sut.Update(_address, true);

        var item = _sut.Get(_address);
        item.ShouldNotBeNull();
        item.Value.Count.ShouldBe(5u);
    }

    [TestMethod]
    public void Update_ReachingThreshold_MarksAddressAsSuspicious()
    {
        for (var i = 0; i < 7; i++)
        {
            _sut.Update(_address, true);
            _timeProvider.Now = _timeProvider.Now.AddSeconds(1);
        }

        _sut.Get(_address)!.Value.IsSuspicious.ShouldBeFalse();

        _sut.Update(_address, true);

        _sut.Get(_address)!.Value.IsSuspicious.ShouldBeTrue();
    }

    [TestMethod]
    public void Update_KeepsCountersPerAddressSeparate()
    {
        _sut.Update(_address, false);
        _sut.Update(_otherAddress, true);

        _sut.Get(_address)!.Value.Count.ShouldBe(1u);
        _sut.Get(_otherAddress)!.Value.Count.ShouldBe(4u);
    }
}
