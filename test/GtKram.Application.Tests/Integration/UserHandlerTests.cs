using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Queries;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using IdentityErrors = GtKram.Domain.Errors.Identity;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class UserHandlerTests : UserIntegrationTestBase
{
    public UserHandlerTests(TestContext context) : base(context)
    {
    }

    [TestMethod]
    public async Task HandleGetAllUsers_WithoutRole_ReturnsAllUsers()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var sellerId = await CreateUserAsync(services, "Seller", "seller@example.test", [UserRoleType.Seller]);
        var managerId = await CreateUserAsync(services, "Manager", "manager@example.test", [UserRoleType.Manager]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new GetAllUsersQuery(), _cancellationToken);

        result.Length.ShouldBe(2);
        result.Select(u => u.Id).ShouldBe(new[] { sellerId, managerId }, ignoreOrder: true);
    }

    [TestMethod]
    public async Task HandleGetAllUsers_WithRole_FiltersUsers()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        await CreateUserAsync(services, "Seller", "seller@example.test", [UserRoleType.Seller]);
        var managerId = await CreateUserAsync(services, "Manager", "manager@example.test", [UserRoleType.Manager]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new GetAllUsersQuery(UserRoleType.Manager), _cancellationToken);

        var user = result.ShouldHaveSingleItem();
        user.Id.ShouldBe(managerId);
        user.Roles.ShouldBe([UserRoleType.Manager]);
    }

    [TestMethod]
    public async Task HandleFindUserById_DelegatesToRepository()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new FindUserByIdQuery(userId), _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Id.ShouldBe(userId);
        result.Value.Email.ShouldBe("foo@example.test");
    }

    [TestMethod]
    public async Task HandleFindUserById_WhenUserNotFound_ReturnsNotFound()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<IMediator>();

        var result = await sut.Send(new FindUserByIdQuery(Guid.NewGuid()), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.NotFound);
    }

    [TestMethod]
    public async Task HandleUpdateCurrentUser_WithoutCurrentUser_ReturnsUnauthorized()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)null);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new UpdateCurrentUserCommand("New Name"), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Unauthorized);
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Name.ShouldBe("Foo");
    }

    [TestMethod]
    public async Task HandleUpdateCurrentUser_WithCurrentUser_UpdatesOwnName()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        _currentUser.Id.Returns((Guid?)userId);
        _currentUser.IsAdmin.Returns(false);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new UpdateCurrentUserCommand("New Name"), _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Name.ShouldBe("New Name");
        user.Value.Roles.ShouldBe([UserRoleType.Seller]);
    }

    [TestMethod]
    public async Task HandleCreateUser_DelegatesToUserService()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.IsAdmin.Returns(false);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new CreateUserCommand("Foo", "foo@example.test", [UserRoleType.Manager], "https://example.test/confirm"),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await services.GetRequiredService<IUsers>().FindById(result.Value, _cancellationToken);
        user.IsError.ShouldBeFalse();
        user.Value.Name.ShouldBe("Foo");
        user.Value.Email.ShouldBe("foo@example.test");
        user.Value.Roles.ShouldBe([UserRoleType.Manager]);

        var email = await GetSingleQueuedEmailAsync(services);
        email.Recipient.ShouldBe("foo@example.test");
        var callback = ExtractCallbackUrl(email.Body!);
        callback.AbsolutePath.ShouldBe("/confirm");
        GetQueryValue(callback, "id").ShouldBe(result.Value.ToString());
        GetQueryValue(callback, "token").ShouldNotBeNullOrWhiteSpace();
    }

    [TestMethod]
    public async Task HandleUpdateUser_DelegatesToUserService()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.IsAdmin.Returns(false);
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Manager]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new UpdateUserCommand(userId, "New Name", [UserRoleType.Seller]),
            _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.Value.Name.ShouldBe("New Name");
        user.Value.Roles.ShouldBe([UserRoleType.Seller]);
    }

    [TestMethod]
    public async Task HandleUpdateUser_NonAdminTargetingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.IsAdmin.Returns(false);
        var adminId = await CreateUserAsync(services, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(
            new UpdateUserCommand(adminId, "New Name", null),
            _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var user = await services.GetRequiredService<IUsers>().FindById(adminId, _cancellationToken);
        user.Value.Name.ShouldBe("Admin");
        user.Value.Roles.ShouldBe([UserRoleType.Administrator]);
    }

    [TestMethod]
    public async Task HandleRemoveUser_DelegatesToUserService()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.IsAdmin.Returns(true);
        var userId = await CreateUserAsync(services, "Foo", "foo@example.test", [UserRoleType.Seller]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new RemoveUserCommand(userId), _cancellationToken);

        result.IsError.ShouldBeFalse();
        var user = await services.GetRequiredService<IUsers>().FindById(userId, _cancellationToken);
        user.FirstError.ShouldBe(IdentityErrors.NotFound);
    }

    [TestMethod]
    public async Task HandleRemoveUser_NonAdminRemovingAdmin_ReturnsForbidden()
    {
        await using var scope = _fixture.CreateScope();
        var services = scope.ServiceProvider;
        _currentUser.IsAdmin.Returns(false);
        var adminId = await CreateUserAsync(services, "Admin", "admin@example.test", [UserRoleType.Administrator]);
        var sut = services.GetRequiredService<IMediator>();

        var result = await sut.Send(new RemoveUserCommand(adminId), _cancellationToken);

        result.FirstError.ShouldBe(IdentityErrors.Forbidden);
        var user = await services.GetRequiredService<IUsers>().FindById(adminId, _cancellationToken);
        user.IsError.ShouldBeFalse();
    }
}
