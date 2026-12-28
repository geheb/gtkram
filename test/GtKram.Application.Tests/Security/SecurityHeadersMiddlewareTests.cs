using GtKram.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Shouldly;

namespace GtKram.Application.Tests.Security;

[TestClass]
public sealed class SecurityHeadersMiddlewareTests
{
    [TestMethod]
    public async Task Invoke_SetsSecurityHeadersAndNonce()
    {
        var nextCalled = false;
        var sut = new SecurityHeadersMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = new DefaultHttpContext();

        await sut.Invoke(context);

        nextCalled.ShouldBeTrue();

        var nonce = context.Items[SecurityHeadersMiddleware.NonceKey].ShouldBeAssignableTo<string>();
        nonce.ShouldNotBeNullOrWhiteSpace();
        Convert.FromBase64String(nonce).Length.ShouldBe(16);

        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain($"script-src 'self' 'nonce-{nonce}';");
        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain("default-src 'self';");
        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain("frame-ancestors 'none';");
        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain("object-src 'none';");
        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain("base-uri 'self';");
        context.Response.Headers.ContentSecurityPolicy.ToString()
            .ShouldContain("form-action 'self';");

        context.Response.Headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        context.Response.Headers["X-Frame-Options"].ToString().ShouldBe("DENY");
        context.Response.Headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        context.Response.Headers["Permissions-Policy"].ToString().ShouldBe("camera=self, microphone=(), geolocation=()");
    }

    [TestMethod]
    public async Task Invoke_GeneratesDifferentNoncePerRequest()
    {
        var sut = new SecurityHeadersMiddleware(_ => Task.CompletedTask);
        var first = new DefaultHttpContext();
        var second = new DefaultHttpContext();

        await sut.Invoke(first);
        await sut.Invoke(second);

        var firstNonce = (string)first.Items[SecurityHeadersMiddleware.NonceKey]!;
        var secondNonce = (string)second.Items[SecurityHeadersMiddleware.NonceKey]!;

        firstNonce.ShouldNotBe(secondNonce);
        first.Response.Headers.ContentSecurityPolicy.ToString().ShouldContain(firstNonce);
        second.Response.Headers.ContentSecurityPolicy.ToString().ShouldContain(secondNonce);
    }
}
