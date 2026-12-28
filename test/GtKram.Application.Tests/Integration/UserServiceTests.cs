using ErrorOr;
using GtKram.Application.Services;
using GtKram.Application.UseCases.User.Commands;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using IdentityErrors = GtKram.Domain.Errors.Identity;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class UserServiceTests : UserIntegrationTestBase
{
    public UserServiceTests(TestContext context) : base(context)
    {
    }

    [TestMethod]
    public async Task Create_WithInvalidEmail_ReturnsInvalidEmailError()
    {
        await using var scope = _fixture.CreateScope();
        var errorDescriber = scope.ServiceProvider.GetRequiredService<IdentityErrorDescriber>();
        _emailValidator.Validate("invalid", Arg.Any<CancellationToken>()).Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Create(
            new CreateUserCommand("Foo", "invalid", [UserRoleType.Manager], "https://example.test/confirm"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.InvalidEmail("invalid").Code);
        (await scope.ServiceProvider.GetRequiredService<IUsers>().GetAll(_cancellationToken)).ShouldBeEmpty();
        (await GetQueuedEmailsAsync(scope.ServiceProvider)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task Create_NonAdminWithAdminRole_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Create(
            new CreateUserCommand("Foo", "foo@example.test", [UserRoleType.Administrator], "https://example.test/confirm"),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        (await scope.ServiceProvider.GetRequiredService<IUsers>().GetAll(_cancellationToken)).ShouldBeEmpty();
        (await GetQueuedEmailsAsync(scope.ServiceProvider)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task Create_NonAdminWithManagerRole_CreatesUserAndEnqueuesConfirmation()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Create(
            new CreateUserCommand("Foo", "foo@example.test", [UserRoleType.Manager], "https://example.test/confirm"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(result.Value, _cancellationToken);
        user.IsError.ShouldBeFalse();
        user.Value.Name.ShouldBe("Foo");
        user.Value.Email.ShouldBe("foo@example.test");
        user.Value.Roles.ShouldBe([UserRoleType.Manager]);
        user.Value.IsEmailConfirmed.ShouldBeFalse();

        var email = await GetSingleQueuedEmailAsync(scope.ServiceProvider);
        email.Recipient.ShouldBe("foo@example.test");
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/confirm");
        GetQueryValue(callback, "id").ShouldBe(result.Value.ToString());
        var token = GetQueryValue(callback, "token");
        token.ShouldNotBeNullOrWhiteSpace();

        var verify = await scope.ServiceProvider.GetRequiredService<IUserAuthenticator>()
            .VerifyConfirmRegistrationToken(result.Value, token!, _cancellationToken);
        verify.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task Create_AdminWithAdminRole_CreatesUser()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(true);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Create(
            new CreateUserCommand("Foo", "foo@example.test", [UserRoleType.Administrator], "https://example.test/confirm"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(result.Value, _cancellationToken);
        user.IsError.ShouldBeFalse();
        user.Value.Roles.ShouldBe([UserRoleType.Administrator]);
        (await GetSingleQueuedEmailAsync(scope.ServiceProvider)).Recipient.ShouldBe("foo@example.test");
    }

    [TestMethod]
    public async Task Create_WhenEnqueueConfirmationFails_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var services = scope.ServiceProvider;
        var emailService = Substitute.For<IEmailService>();
        emailService.EnqueueConfirmRegistration(Arg.Any<User>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Error.Failure("smtp.failed", "failed"));
        var sut = new UserService(
            services.GetRequiredService<IdentityErrorDescriber>(),
            emailService,
            _currentUser,
            services.GetRequiredService<IUsers>(),
            services.GetRequiredService<IUserAuthenticator>(),
            _emailValidator);

        var result = await sut.Create(
            new CreateUserCommand("Foo", "foo@example.test", [UserRoleType.Manager], "https://example.test/confirm"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe("smtp.failed");
        (await services.GetRequiredService<IUsers>().GetAll(_cancellationToken)).ShouldHaveSingleItem();
    }

    [TestMethod]
    public async Task Update_WhenUserNotFound_ReturnsNotFound()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Update(Guid.NewGuid(), "New Name", null, _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
    }

    [TestMethod]
    public async Task Update_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Update(adminId, "New Name", null, _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(adminId, _cancellationToken);
        user.Value.Name.ShouldBe("Admin");
        user.Value.Roles.ShouldBe([UserRoleType.Administrator]);
    }

    [TestMethod]
    public async Task Update_NonAdminPromotingToAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var managerId = await CreateUserAsync(scope.ServiceProvider, "Manager", "manager@example.test", [UserRoleType.Manager]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Update(managerId, null, [UserRoleType.Administrator], _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(managerId, _cancellationToken);
        user.Value.Roles.ShouldBe([UserRoleType.Manager]);
    }

    [TestMethod]
    public async Task Update_NonAdminUpdatingNonAdmin_UpdatesUser()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var managerId = await CreateUserAsync(scope.ServiceProvider, "Manager", "manager@example.test", [UserRoleType.Manager]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Update(managerId, "New Name", [UserRoleType.Seller], _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(managerId, _cancellationToken);
        user.Value.Name.ShouldBe("New Name");
        user.Value.Roles.ShouldBe([UserRoleType.Seller]);
    }

    [TestMethod]
    public async Task Update_AdminUpdatingAdmin_UpdatesUser()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(true);
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Update(adminId, "New Name", [UserRoleType.Administrator], _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(adminId, _cancellationToken);
        user.Value.Name.ShouldBe("New Name");
        user.Value.Roles.ShouldBe([UserRoleType.Administrator]);
    }

    [TestMethod]
    public async Task Remove_WhenUserNotFound_ReturnsNotFound()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Remove(Guid.NewGuid(), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
    }

    [TestMethod]
    public async Task Remove_NonAdminRemovingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var adminId = await CreateUserAsync(scope.ServiceProvider, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Remove(adminId, _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(adminId, _cancellationToken);
        user.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task Remove_User_DeletesUser()
    {
        await using var scope = _fixture.CreateScope();
        _currentUser.IsAdmin.Returns(false);
        var sellerId = await CreateUserAsync(scope.ServiceProvider, "Seller", "seller@example.test", [UserRoleType.Seller]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.Remove(sellerId, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await scope.ServiceProvider.GetRequiredService<IUsers>().FindById(sellerId, _cancellationToken);
        user.FirstError.ShouldBe(IdentityErrors.NotFound);
        (await scope.ServiceProvider.GetRequiredService<IUsers>().GetAll(_cancellationToken)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task EnqueueConfirmRegistration_PreservesQueryAndAppendsToken()
    {
        await using var scope = _fixture.CreateScope();
        var userId = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Seller], isEmailConfirmed: false);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.EnqueueConfirmRegistration(
            userId,
            "https://example.test/confirm?culture=de&x=1",
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var email = await GetSingleQueuedEmailAsync(scope.ServiceProvider);
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/confirm");
        GetQueryValue(callback, "id").ShouldBe(userId.ToString());
        GetQueryValue(callback, "culture").ShouldBe("de");
        GetQueryValue(callback, "x").ShouldBe("1");
        var token = GetQueryValue(callback, "token");
        token.ShouldNotBeNullOrWhiteSpace();

        var verify = await scope.ServiceProvider.GetRequiredService<IUserAuthenticator>()
            .VerifyConfirmRegistrationToken(userId, token!, _cancellationToken);
        verify.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task EnqueueConfirmRegistration_WhenUserNotFound_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.EnqueueConfirmRegistration(Guid.NewGuid(), "https://example.test/confirm", _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
        (await GetQueuedEmailsAsync(scope.ServiceProvider)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task EnqueueConfirmRegistration_WhenAlreadyConfirmed_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var userId = await CreateUserAsync(scope.ServiceProvider, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var sut = scope.ServiceProvider.GetRequiredService<UserService>();

        var result = await sut.EnqueueConfirmRegistration(userId, "https://example.test/confirm", _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.AlreadyActivated);
        (await GetQueuedEmailsAsync(scope.ServiceProvider)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task EnqueueConfirmRegistration_WhenEmailFails_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], isEmailConfirmed: false);
        var emailService = Substitute.For<IEmailService>();
        emailService.EnqueueConfirmRegistration(Arg.Any<User>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Error.Failure("email.failed", "failed"));
        var sut = new UserService(
            services.GetRequiredService<IdentityErrorDescriber>(),
            emailService,
            _currentUser,
            services.GetRequiredService<IUsers>(),
            services.GetRequiredService<IUserAuthenticator>(),
            _emailValidator);

        var result = await sut.EnqueueConfirmRegistration(userId, "https://example.test/confirm", _cancellationToken);

        result.FirstError.Code.ShouldBe("email.failed");
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }
}
