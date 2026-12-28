using ErrorOr;
using GtKram.Application.Services;
using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Handlers;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using IdentityErrors = GtKram.Domain.Errors.Identity;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class EmailHandlerTests : UserIntegrationTestBase
{
    public EmailHandlerTests(TestContext context) : base(context)
    {
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        _currentUser.Id.Returns((Guid?)null);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("new@example.test", "Password1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Email.ShouldBe("foo@example.test");
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WhenUserNotFound_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.Id.Returns((Guid?)Guid.NewGuid());
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("new@example.test", "Password1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WithDuplicateEmail_ReturnsDuplicateEmailError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        await CreateUserAsync(services, "Bar", "bar@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        var errorDescriber = services.GetRequiredService<IdentityErrorDescriber>();
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("bar@example.test", "Password1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.DuplicateEmail("bar@example.test").Code);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WithWrongPassword_ReturnsPasswordMismatch()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        _currentUser.Id.Returns((Guid?)userId);
        var errorDescriber = services.GetRequiredService<IdentityErrorDescriber>();
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("new@example.test", "Wrong1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.PasswordMismatch().Code);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WhenTokenCreationFails_ReturnsErrorAndDoesNotSendEmail()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        _currentUser.Id.Returns((Guid?)userId);
        _emailValidator.Validate("invalid", Arg.Any<CancellationToken>()).Returns(false);
        var errorDescriber = services.GetRequiredService<IdentityErrorDescriber>();
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("invalid", "Password1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe(errorDescriber.InvalidEmail("invalid").Code);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_IsSuccess_UsesNewEmailAndCallbackUrl()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        _currentUser.Id.Returns((Guid?)userId);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendChangeEmailCommand("new@example.test", "Password1!", "https://example.test/change?culture=de"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Email.ShouldBe("foo@example.test");

        var email = await GetSingleQueuedEmailAsync(services);
        email.Recipient.ShouldBe("new@example.test");
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/change");
        GetQueryValue(callback, "id").ShouldBe(userId.ToString());
        GetQueryValue(callback, "culture").ShouldBe("de");
        var token = GetQueryValue(callback, "token");
        token.ShouldNotBeNullOrWhiteSpace();

        var confirm = await services.GetRequiredService<IUserAuthenticator>()
            .ConfirmChangeEmail(userId, "new@example.test", token!, _cancellationToken);
        confirm.IsError.ShouldBeFalse();
        user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Email.ShouldBe("new@example.test");
    }

    [TestMethod]
    public async Task HandleSendChangeEmail_WhenEnqueueFails_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        _currentUser.Id.Returns((Guid?)userId);
        var emailService = Substitute.For<IEmailService>();
        emailService.EnqueueChangeEmail(Arg.Any<User>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Error.Failure("email.failed", "failed"));
        var sut = CreateEmailHandler(services, emailService);

        var result = await sut.Handle(
            new SendChangeEmailCommand("new@example.test", "Password1!", "https://example.test/change"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe("email.failed");
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendResetPassword_WhenUserNotFound_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendResetPasswordCommand("foo@example.test", "https://example.test/reset"),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendResetPassword_IsSuccess_UsesCallbackUrl()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], "Password1!");
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendResetPasswordCommand("foo@example.test", "https://example.test/reset?culture=de"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var email = await GetSingleQueuedEmailAsync(services);
        email.Recipient.ShouldBe("foo@example.test");
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/reset");
        GetQueryValue(callback, "id").ShouldBe(userId.ToString());
        GetQueryValue(callback, "culture").ShouldBe("de");
        var token = GetQueryValue(callback, "token");
        token.ShouldNotBeNullOrWhiteSpace();

        var verify = await services.GetRequiredService<IUserAuthenticator>()
            .VerifyResetPasswordToken(userId, token!, _cancellationToken);
        verify.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleSendResetPassword_WhenEnqueueFails_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var emailService = Substitute.For<IEmailService>();
        emailService.EnqueueResetPassword(Arg.Any<User>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Error.Failure("email.failed", "failed"));
        var sut = CreateEmailHandler(services, emailService);

        var result = await sut.Handle(
            new SendResetPasswordCommand("foo@example.test", "https://example.test/reset"),
            _cancellationToken);

        result.FirstError.Code.ShouldBe("email.failed");
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleSendConfirmRegistration_DelegatesToUserService()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller], isEmailConfirmed: false);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendConfirmRegistrationCommand(userId, "https://example.test/confirm?culture=de"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var email = await GetSingleQueuedEmailAsync(services);
        email.Recipient.ShouldBe("foo@example.test");
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/confirm");
        GetQueryValue(callback, "id").ShouldBe(userId.ToString());
        GetQueryValue(callback, "culture").ShouldBe("de");
        var token = GetQueryValue(callback, "token");
        token.ShouldNotBeNullOrWhiteSpace();

        var verify = await services.GetRequiredService<IUserAuthenticator>()
            .VerifyConfirmRegistrationToken(userId, token!, _cancellationToken);
        verify.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task HandleSendConfirmRegistration_WhenUserNotFound_ReturnsError()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new SendConfirmRegistrationCommand(Guid.NewGuid(), "https://example.test/confirm"),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
        (await GetQueuedEmailsAsync(services)).ShouldBeEmpty();
    }

    private EmailHandler CreateEmailHandler(IServiceProvider services, IEmailService emailService) =>
        new(
            services.GetRequiredService<IdentityErrorDescriber>(),
            services.GetRequiredService<IUsers>(),
            _currentUser,
            services.GetRequiredService<IUserAuthenticator>(),
            emailService,
            services.GetRequiredService<UserService>());
}
