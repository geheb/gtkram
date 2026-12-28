using System.Security.Claims;
using GtKram.Application.UseCases.User.Models;
using GtKram.Infrastructure.AspNetCore;
using Microsoft.AspNetCore.Http;
using Shouldly;

namespace GtKram.Application.Tests.AspNetCore;

[TestClass]
public sealed class HttpContextCurrentUserTests
{
    private static readonly Guid _userId = Guid.NewGuid();

    [TestMethod]
    public void Properties_WithoutHttpContext_ReturnEmptyValues()
    {
        var sut = new HttpContextCurrentUser(new HttpContextAccessor());

        sut.Id.ShouldBeNull();
        sut.Email.ShouldBeNull();
        sut.IsAdmin.ShouldBeFalse();
    }

    [TestMethod]
    public void Properties_WithUnauthenticatedUser_ReturnEmptyValues()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity())
        };
        var sut = new HttpContextCurrentUser(new HttpContextAccessor { HttpContext = context });

        sut.Id.ShouldBeNull();
        sut.Email.ShouldBeNull();
        sut.IsAdmin.ShouldBeFalse();
    }

    [TestMethod]
    public void Properties_WithAuthenticatedAdmin_ReturnClaims()
    {
        var context = new DefaultHttpContext
        {
            User = CreatePrincipal(_userId, "admin@example.test", Roles.Admin)
        };
        var sut = new HttpContextCurrentUser(new HttpContextAccessor { HttpContext = context });

        sut.Id.ShouldBe(_userId);
        sut.Email.ShouldBe("admin@example.test");
        sut.IsAdmin.ShouldBeTrue();
    }

    [TestMethod]
    public void Properties_WithNonAdminRole_IsAdminFalse()
    {
        var context = new DefaultHttpContext
        {
            User = CreatePrincipal(_userId, "seller@example.test", Roles.Seller)
        };
        var sut = new HttpContextCurrentUser(new HttpContextAccessor { HttpContext = context });

        sut.Id.ShouldBe(_userId);
        sut.Email.ShouldBe("seller@example.test");
        sut.IsAdmin.ShouldBeFalse();
    }

    [TestMethod]
    public void Properties_WithInvalidNameIdentifier_ReturnsNullId()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "not-a-guid"),
                new Claim(ClaimTypes.Email, "user@example.test")
            ],
            "Test");
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
        var sut = new HttpContextCurrentUser(new HttpContextAccessor { HttpContext = context });

        sut.Id.ShouldBeNull();
        sut.Email.ShouldBe("user@example.test");
        sut.IsAdmin.ShouldBeFalse();
    }

    private static ClaimsPrincipal CreatePrincipal(Guid id, string email, string role)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, id.ToString()),
                new Claim(ClaimTypes.Email, email),
                new Claim(ClaimTypes.Role, role)
            ],
            "Test");
        return new ClaimsPrincipal(identity);
    }
}
