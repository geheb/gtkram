using GtKram.Application.Services;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using IdentityErrors = GtKram.Domain.Errors.Identity;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class UserManagementTests : UserIntegrationTestBase
{
    public UserManagementTests(TestContext context) : base(context)
    {
    }

    [TestMethod]
    public async Task Create_DuplicateEmail_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();
        var errorDescriber = scope.ServiceProvider.GetRequiredService<IdentityErrorDescriber>();

        var first = await users.Create("Foo", "foo@example.test", [UserRoleType.Seller], _cancellationToken);
        first.IsError.ShouldBeFalse();

        var second = await users.Create("Bar", "FOO@example.test", [UserRoleType.Seller], _cancellationToken);

        second.IsError.ShouldBeTrue();
        second.FirstError.Code.ShouldBe(errorDescriber.DuplicateEmail("FOO@example.test").Code);
        (await users.GetAll(_cancellationToken)).Length.ShouldBe(1);
    }

    [TestMethod]
    public async Task Update_RolesChanged_UpdatesRolesAndSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var created = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, created);

        var result = await users.Update(created, null, [UserRoleType.Manager, UserRoleType.Checkout], _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await users.FindById(created, _cancellationToken);
        user.IsError.ShouldBeFalse();
        user.Value.Roles.ShouldBe([UserRoleType.Manager, UserRoleType.Checkout]);
        (await GetSecurityStampAsync(scope.ServiceProvider, created)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task Update_NameChanged_DoesNotUpdateSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var created = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, created);

        var result = await users.Update(created, "New Name", null, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await users.FindById(created, _cancellationToken);
        user.Value.Name.ShouldBe("New Name");
        user.Value.Roles.ShouldBe([UserRoleType.Seller]);
        (await GetSecurityStampAsync(scope.ServiceProvider, created)).ShouldBe(stampBefore);
    }

    [TestMethod]
    public async Task Update_SameRoles_DoesNotUpdateSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var created = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Manager, UserRoleType.Seller]);
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, created);

        var result = await users.Update(created, null, [UserRoleType.Manager, UserRoleType.Seller], _cancellationToken);

        result.IsError.ShouldBeFalse();
        (await GetSecurityStampAsync(scope.ServiceProvider, created)).ShouldBe(stampBefore);
    }

    [TestMethod]
    public async Task AddRoles_AppendsRolesAndUpdatesSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var created = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, created);

        var result = await users.AddRoles(created, [UserRoleType.Manager], _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await users.FindById(created, _cancellationToken);
        user.Value.Roles.ShouldContain(UserRoleType.Seller);
        user.Value.Roles.ShouldContain(UserRoleType.Manager);
        (await GetSecurityStampAsync(scope.ServiceProvider, created)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task Disable_ClearsUserDataAndUpdatesSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var created = await CreateUserAsync(scope.ServiceProvider, "Foo Bar", "foo@example.test", [UserRoleType.Manager], "Password1!");
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, created);

        var result = await users.Disable(created, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await users.FindById(created, _cancellationToken);
        user.IsError.ShouldBeFalse();
        user.Value.Email.ShouldEndWith("@disabled");
        user.Value.Name.ShouldBe("FB");
        user.Value.Roles.ShouldBeEmpty();
        user.Value.IsEmailConfirmed.ShouldBeFalse();
        (await users.GetAll(_cancellationToken)).ShouldBeEmpty();
        (await GetSecurityStampAsync(scope.ServiceProvider, created)).ShouldNotBe(stampBefore);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        (await userManager.CheckPasswordAsync(
            (await userManager.FindByIdAsync(created.ToString()))!,
            "Password1!")).ShouldBeFalse();
    }

    [TestMethod]
    public async Task UpdateEmail_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.UpdateEmail(adminId, "new@example.test", _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        (await userManager.FindByIdAsync(adminId.ToString()))!.Value.Email.ShouldBe("admin@example.test");
    }

    [TestMethod]
    public async Task UpdateEmail_AdminTargetingAdmin_UpdatesEmail()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        _currentUser.IsAdmin.Returns(true);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.UpdateEmail(adminId, "new@example.test", _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        (await userManager.FindByIdAsync(adminId.ToString()))!.Value.Email.ShouldBe("new@example.test");
    }

    [TestMethod]
    public async Task UpdatePassword_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator], "OldPassword1!");
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.UpdatePassword(adminId, "NewPassword1!", _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var admin = await userManager.FindByIdAsync(adminId.ToString());
        (await userManager.CheckPasswordAsync(admin!, "OldPassword1!")).ShouldBeTrue();
        (await userManager.CheckPasswordAsync(admin!, "NewPassword1!")).ShouldBeFalse();
    }

    [TestMethod]
    public async Task UpdatePassword_AdminTargetingAdmin_UpdatesPassword()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator], "OldPassword1!");
        _currentUser.IsAdmin.Returns(true);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.UpdatePassword(adminId, "NewPassword1!", _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var admin = await userManager.FindByIdAsync(adminId.ToString());
        (await userManager.CheckPasswordAsync(admin!, "NewPassword1!")).ShouldBeTrue();
    }

    [TestMethod]
    public async Task ChangePassword_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator], "OldPassword1!");
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.ChangePassword(adminId, "OldPassword1!", "NewPassword1!", _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var admin = await userManager.FindByIdAsync(adminId.ToString());
        (await userManager.CheckPasswordAsync(admin!, "OldPassword1!")).ShouldBeTrue();
    }

    [TestMethod]
    public async Task ChangePassword_NonAdminOwnUser_ChangesPassword()
    {
        await using var scope = _fixture.CreateScope();
        var sellerId = await CreateUserAsync(scope.ServiceProvider, "Seller", "seller@example.test", [UserRoleType.Seller], "OldPassword1!");
        _currentUser.IsAdmin.Returns(false);
        _currentUser.Id.Returns(sellerId);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.ChangePassword(sellerId, "OldPassword1!", "NewPassword1!", _cancellationToken);

        result.IsError.ShouldBeFalse();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var seller = await userManager.FindByIdAsync(sellerId.ToString());
        (await userManager.CheckPasswordAsync(seller!, "NewPassword1!")).ShouldBeTrue();
    }

    [TestMethod]
    public async Task ResetOtp_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var admin = (await userManager.FindByIdAsync(adminId.ToString()))!;
        (await userManager.SetTwoFactorEnabledAsync(admin, true)).Succeeded.ShouldBeTrue();
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.ResetOtp(adminId, _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        admin = (await userManager.FindByIdAsync(adminId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(admin)).ShouldBeTrue();
    }

    [TestMethod]
    public async Task ResetOtp_AdminTargetingAdmin_DisablesOtpAndUpdatesSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var admin = (await userManager.FindByIdAsync(adminId.ToString()))!;
        (await userManager.SetTwoFactorEnabledAsync(admin, true)).Succeeded.ShouldBeTrue();
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, adminId);
        _currentUser.IsAdmin.Returns(true);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.ResetOtp(adminId, _cancellationToken);

        result.IsError.ShouldBeFalse();
        admin = (await userManager.FindByIdAsync(adminId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(admin)).ShouldBeFalse();
        (await GetSecurityStampAsync(scope.ServiceProvider, adminId)).ShouldNotBe(stampBefore);
    }

    [TestMethod]
    public async Task EnableOtp_WithInvalidCode_ReturnsErrorAndDoesNotEnable()
    {
        await using var scope = _fixture.CreateScope();
        var userId = await CreateUserAsync(scope.ServiceProvider, "User", "user@example.test", [UserRoleType.Seller]);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded.ShouldBeTrue();
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, userId);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.EnableOtp(userId, true, "000000", _cancellationToken);

        result.FirstError.ShouldBe(GtKram.Domain.Errors.Internal.InvalidCode);
        user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeFalse();
        (await GetSecurityStampAsync(scope.ServiceProvider, userId)).ShouldBe(stampBefore);
    }

    [TestMethod]
    public async Task EnableOtp_WithValidCode_EnablesOtpAndUpdatesSecurityStamp()
    {
        await using var scope = _fixture.CreateScope();
        var userId = await CreateUserAsync(scope.ServiceProvider, "User", "user@example.test", [UserRoleType.Seller]);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded.ShouldBeTrue();
        user = (await userManager.FindByIdAsync(userId.ToString()))!;
        var key = await userManager.GetAuthenticatorKeyAsync(user);
        key.ShouldNotBeNullOrWhiteSpace();
        var code = GenerateTotp(key!);
        var stampBefore = await GetSecurityStampAsync(scope.ServiceProvider, userId);
        var sut = scope.ServiceProvider.GetRequiredService<IUserAuthenticator>();

        var result = await sut.EnableOtp(userId, true, code, _cancellationToken);

        result.IsError.ShouldBeFalse($"{result.FirstError.Code}: {result.FirstError.Description}");
        user = (await userManager.FindByIdAsync(userId.ToString()))!;
        (await userManager.GetTwoFactorEnabledAsync(user)).ShouldBeTrue();
        (await GetSecurityStampAsync(scope.ServiceProvider, userId)).ShouldNotBe(stampBefore);
    }
}
