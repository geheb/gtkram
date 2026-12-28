using System.Net;
using System.Security.Claims;
using GtKram.Application.Tests.Fixtures;
using GtKram.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace GtKram.Application.Tests.Security;

[TestClass]
public sealed class BlockerMiddlewareTests
{
    private static readonly IPAddress _address = IPAddress.Parse("203.0.113.5");

    private TestTimeProvider _timeProvider = null!;
    private MemoryCache _memoryCache = null!;
    private BlacklistCache _blacklist = null!;

    [TestInitialize]
    public void Init()
    {
        _timeProvider = new TestTimeProvider { Now = DateTimeOffset.UtcNow };
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _blacklist = new BlacklistCache(_memoryCache, _timeProvider);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _memoryCache.Dispose();
    }

    [TestMethod]
    public async Task Invoke_WithoutRemoteAddress_CallsNext()
    {
        var nextCalled = false;
        var sut = new BlockerMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = CreateContext(null);

        await sut.Invoke(context);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [TestMethod]
    public async Task Invoke_WithLoopbackAddress_CallsNext()
    {
        var nextCalled = false;
        var sut = new BlockerMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = CreateContext(IPAddress.Loopback);

        await sut.Invoke(context);

        nextCalled.ShouldBeTrue();
    }

    [TestMethod]
    public async Task Invoke_WithAuthenticatedUser_CallsNextEvenWhenSuspicious()
    {
        MakeSuspicious(_address);
        var nextCalled = false;
        var sut = new BlockerMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = CreateContext(_address, authenticated: true);

        await sut.Invoke(context);

        nextCalled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [TestMethod]
    public async Task Invoke_WithSuspiciousAddress_ReturnsBannedResponse()
    {
        MakeSuspicious(_address);
        var nextCalled = false;
        var sut = new BlockerMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = CreateContext(_address);
        using var body = new MemoryStream();
        context.Response.Body = body;

        await sut.Invoke(context);

        nextCalled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status418ImATeapot);
        context.Response.Headers.Connection.ToString().ShouldBe("close");
        body.Position = 0;
        using var reader = new StreamReader(body);
        (await reader.ReadToEndAsync()).ShouldBe("You are banned on this site!");
    }

    [TestMethod]
    public async Task Invoke_NotFoundForTrackedAddress_IncrementsCounter()
    {
        _blacklist.Update(_address, false);
        var sut = new BlockerMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
        var context = CreateContext(_address);

        await sut.Invoke(context);

        _blacklist.Get(_address)!.Value.Count.ShouldBe(2u);
    }

    [TestMethod]
    public async Task Invoke_NotFoundOnErrorPath_DoesNotIncrementCounter()
    {
        _blacklist.Update(_address, false);
        var sut = new BlockerMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
        var context = CreateContext(_address);
        context.Request.Path = "/Error/404";

        await sut.Invoke(context);

        _blacklist.Get(_address)!.Value.Count.ShouldBe(1u);
    }

    [TestMethod]
    public async Task Invoke_SuccessfulResponse_DoesNotUpdateCounter()
    {
        _blacklist.Update(_address, false);
        var sut = new BlockerMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var context = CreateContext(_address);

        await sut.Invoke(context);

        _blacklist.Get(_address)!.Value.Count.ShouldBe(1u);
    }

    private void MakeSuspicious(IPAddress address)
    {
        for (var i = 0; i < 8; i++)
        {
            _blacklist.Update(address, true);
        }

        _blacklist.Get(address)!.Value.IsSuspicious.ShouldBeTrue();
    }

    private DefaultHttpContext CreateContext(IPAddress? address, bool authenticated = false)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton(_blacklist)
                .BuildServiceProvider()
        };
        context.Connection.RemoteIpAddress = address;

        if (authenticated)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "user")],
                "Test"));
        }

        return context;
    }
}
