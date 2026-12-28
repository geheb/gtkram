using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Queries;
using GtKram.Domain.Models;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using IdentityErrors = GtKram.Domain.Errors.Identity;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class AuthHandlerTests : UserIntegrationTestBase
{
    public AuthHandlerTests(TestContext context) : base(context)
    {
    }

    [TestMethod]
    public async Task HandleSignOut_SignsOutCurrentUser()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { RequestServices = services };
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new SignOutCommand(), _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleChangePassword_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        _currentUser.Id.Returns((Guid?)null);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new ChangePasswordCommand("OldPassword1!", "NewPassword1!"), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        await ShouldStillHavePasswordAsync(services, userId, "OldPassword1!", "NewPassword1!");
    }

    [TestMethod]
    public async Task HandleChangePassword_UsesCurrentUserIdAndChangesPassword()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        _currentUser.Id.Returns((Guid?)userId);
        _currentUser.IsAdmin.Returns(false);
        var stampBefore = await GetSecurityStampAsync(services, userId);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new ChangePasswordCommand("OldPassword1!", "NewPassword1!"), _cancellationToken);

        result.IsError.ShouldBeFalse();
        await ShouldStillHavePasswordAsync(services, userId, "NewPassword1!", "OldPassword1!");
        (await GetSecurityStampAsync(services, userId)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task HandleChangePassword_WithWrongCurrentPassword_ReturnsPasswordMismatch()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        _currentUser.Id.Returns((Guid?)userId);
        _currentUser.IsAdmin.Returns(false);
        var errorDescriber = services.GetRequiredService<IdentityErrorDescriber>();
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new ChangePasswordCommand("WrongPassword1!", "NewPassword1!"), _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.PasswordMismatch().Code);
        await ShouldStillHavePasswordAsync(services, userId, "OldPassword1!", "NewPassword1!");
    }

    [TestMethod]
    public async Task HandleEnableOtp_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded.ShouldBeTrue();
        var key = await userManager.GetAuthenticatorKeyAsync((await userManager.FindByIdAsync(userId.ToString()))!);
        var code = GenerateTotp(key!);
        _currentUser.Id.Returns((Guid?)null);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new EnableOtpCommand(code), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleEnableOtp_UsesCurrentUserIdAndEnables()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();
        var code = GenerateTotp(createOtp.Value.SecretKey);
        var stampBefore = await GetSecurityStampAsync(services, userId);

        var result = await sut.Send(new EnableOtpCommand(code), _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeTrue();
        (await GetSecurityStampAsync(services, userId)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task HandleEnableOtp_WithInvalidCode_ReturnsInvalidCode()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();

        var result = await sut.Send(new EnableOtpCommand("000000"), _cancellationToken);

        result.FirstError.ShouldBe(GtKram.Domain.Errors.Internal.InvalidCode);
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleDisableOtp_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();
        var enable = await sut.Send(new EnableOtpCommand(GenerateTotp(createOtp.Value.SecretKey)), _cancellationToken);
        enable.IsError.ShouldBeFalse();
        _currentUser.Id.Returns((Guid?)null);
        var code = GenerateTotp(createOtp.Value.SecretKey);

        var result = await sut.Send(new DisableOtpCommand(code), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeTrue();
    }

    [TestMethod]
    public async Task HandleDisableOtp_UsesCurrentUserIdAndDisables()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();
        var enable = await sut.Send(new EnableOtpCommand(GenerateTotp(createOtp.Value.SecretKey)), _cancellationToken);
        enable.IsError.ShouldBeFalse();
        var stampBefore = await GetSecurityStampAsync(services, userId);
        var code = GenerateTotp(createOtp.Value.SecretKey);

        var result = await sut.Send(new DisableOtpCommand(code), _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeFalse();
        (await GetSecurityStampAsync(services, userId)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task HandleCreateOtp_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)null);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new CreateOtpCommand(), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetAuthenticatorKeyAsync(user)).ShouldBeNull();
    }

    [TestMethod]
    public async Task HandleCreateOtp_UsesCurrentUserId()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new CreateOtpCommand(), _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.IsEnabled.ShouldBeFalse();
        result.Value.SecretKey.ShouldNotBeNullOrWhiteSpace();
        result.Value.AuthUri.ShouldStartWith("otpauth://totp/");
        result.Value.AuthUri.ShouldContain($"secret={result.Value.SecretKey}");
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetAuthenticatorKeyAsync(user)).ShouldBe(result.Value.SecretKey);
    }

    [TestMethod]
    public async Task HandleGetOtp_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();
        _currentUser.Id.Returns((Guid?)null);

        var result = await sut.Send(new GetOtpQuery(), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
    }

    [TestMethod]
    public async Task HandleGetOtp_UsesCurrentUserId()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();
        var createOtp = await sut.Send(new CreateOtpCommand(), _cancellationToken);
        createOtp.IsError.ShouldBeFalse();

        var result = await sut.Send(new GetOtpQuery(), _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.ShouldBe(createOtp.Value);
    }

    [TestMethod]
    public async Task HandleGetOtp_WhenNoKey_ReturnsTwoFactorNotEnabled()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new GetOtpQuery(), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.TwoFactorNotEnabled);
    }

    [TestMethod]
    public async Task HandleUpdateAuth_WithEmailAndPassword_UpdatesBoth()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new UpdateAuthCommand(userId, "new@example.test", "NewPassword1!"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        user.Value.Email.ShouldBe("new@example.test");
        (await userManager.CheckPasswordAsync(user, "NewPassword1!")).ShouldBeTrue();
        (await userManager.CheckPasswordAsync(user, "OldPassword1!")).ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleUpdateAuth_WithEmptyValues_DoesNothing()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        var stampBefore = await GetSecurityStampAsync(services, userId);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new UpdateAuthCommand(userId, "  ", null), _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        user.Value.Email.ShouldBe("foo@example.test");
        (await userManager.CheckPasswordAsync(user, "OldPassword1!")).ShouldBeTrue();
        (await GetSecurityStampAsync(services, userId)).ShouldBe(stampBefore);
    }

    [TestMethod]
    public async Task HandleUpdateAuth_WhenEmailUpdateFails_StopsBeforePasswordUpdate()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        _emailValidator.Validate("invalid", Arg.Any<CancellationToken>()).Returns(false);
        var errorDescriber = services.GetRequiredService<IdentityErrorDescriber>();
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new UpdateAuthCommand(userId, "invalid", "NewPassword1!"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.InvalidEmail("invalid").Code);
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        user.Value.Email.ShouldBe("foo@example.test");
        (await userManager.CheckPasswordAsync(user, "OldPassword1!")).ShouldBeTrue();
        (await userManager.CheckPasswordAsync(user, "NewPassword1!")).ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleUpdateAuth_WhenPasswordUpdateFails_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "OldPassword1!");
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new UpdateAuthCommand(userId, "new@example.test", "x"),
            _cancellationToken);

        result.IsError.ShouldBeTrue();
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        user.Value.Email.ShouldBe("new@example.test");
        (await userManager.CheckPasswordAsync(user, "OldPassword1!")).ShouldBeTrue();
    }

    private static async Task ShouldStillHavePasswordAsync(
        IServiceProvider services,
        Guid userId,
        string expectedPassword,
        string unexpectedPassword)
    {
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.CheckPasswordAsync(user, expectedPassword)).ShouldBeTrue();
        (await userManager.CheckPasswordAsync(user, unexpectedPassword)).ShouldBeFalse();
    }
}
