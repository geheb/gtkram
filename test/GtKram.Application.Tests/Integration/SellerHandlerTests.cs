using GtKram.Application.Options;
using GtKram.Application.Services;
using GtKram.Application.Tests.Fixtures;
using GtKram.Application.UseCases.Bazaar.Commands;
using GtKram.Application.UseCases.Bazaar.Handlers;
using GtKram.Application.UseCases.Bazaar.Queries;
using GtKram.Domain.Errors;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using GtKram.Infrastructure.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class SellerHandlerTests
{
    private const string _mockUserEmail = "foo@bar.baz";

    private readonly CancellationToken _cancellationToken;
    private ServiceFixture _fixture = null!;
    private TimeProvider _mockTimeProvider = null!;
    private ICurrentUser _mockCurrentUser = null!;

    private record Context(Domain.Models.SellerRegistration Registration, Domain.Models.Seller? Seller, Domain.Models.Event Event);

    public SellerHandlerTests(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        _mockTimeProvider = Substitute.For<TimeProvider>();
        _mockTimeProvider.GetUtcNow().Returns(_ => DateTimeOffset.UtcNow);
        _fixture.Services.AddSingleton(_mockTimeProvider);
        _mockCurrentUser = Substitute.For<ICurrentUser>();
        _mockCurrentUser.Id.Returns(Guid.Empty);
        _fixture.Services.AddScoped(_ => _mockCurrentUser);

        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AppSettings() { HeaderTitle = "Header", Organizer = "Organizer", PublicUrl = "http://localhost", Title = "Title", RegisterRulesUrl = "http://localhost" }));
        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ConfirmEmailDataProtectionTokenProviderOptions()));
        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new DataProtectionTokenProviderOptions()));

        var mockEmailValidatorService = Substitute.For<IEmailValidator>();
        mockEmailValidatorService.Validate(Arg.Any<string>(), _cancellationToken).Returns(true);
        _fixture.Services.AddScoped(_ => mockEmailValidatorService);

        var mockUserAuth = Substitute.For<IUserAuthenticator>();
        mockUserAuth.CreateConfirmRegistrationToken(Arg.Any<Guid>(), _cancellationToken).Returns(Guid.NewGuid().ToString());
        _fixture.Services.AddScoped(_ => mockUserAuth);

        _fixture.Services.AddScoped<IEmailService, EmailService>();

        _fixture.Build();

        await _fixture.MigrateDb(_cancellationToken);

        await using var scope = _fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var result = await users.Create("foo", _mockUserEmail, [UserRoleType.Manager], _cancellationToken);
        var identity = await userManager.FindByEmailAsync(_mockUserEmail);
        identity!.Value.IsEmailConfirmed = true;
        await userManager.UpdateAsync(identity);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _fixture.DisposeAsync();
    }

    [TestMethod]
    public async Task CreateSellerRegistrationCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sellerRegRepo = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var sellerReg = await sellerRegRepo.FindByEventIdAndEmail(context.Event.Id, _mockUserEmail, _cancellationToken);

        sellerReg.IsError.ShouldBeFalse();
        sellerReg.Value.PreferredType.ShouldBe(SellerRegistrationPreferredType.Kita);
        sellerReg.Value.ClothingType!.Length.ShouldBe(2);
    }

    [TestMethod]
    public async Task SameUserTwoTimes_CreateSellerRegistrationCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        context.Registration.Phone = "11111";
        context.Registration.Name = "bar";
        context.Registration.ClothingType = [];
        context.Registration.PreferredType = SellerRegistrationPreferredType.None;

        var result = await sut.Handle(new CreateSellerRegistrationCommand(context.Registration, true), _cancellationToken);
        result.IsError.ShouldBeFalse();

        var sellerRegRepo = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var count = await sellerRegRepo.GetCountByEventId(context.Event.Id, _cancellationToken);
        count.Value.ShouldBe(1);

        var sellerReg = await sellerRegRepo.FindByEventIdAndEmail(context.Event.Id, _mockUserEmail, _cancellationToken);
        sellerReg.IsError.ShouldBeFalse();
        sellerReg.Value.Phone.ShouldBe("11111");
        sellerReg.Value.Name.ShouldBe("bar");
        sellerReg.Value.PreferredType.ShouldBe(SellerRegistrationPreferredType.None);
        sellerReg.Value.ClothingType!.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task LimitExceeded_CreateSellerRegistrationCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var reg = new Domain.Models.SellerRegistration { EventId = context.Event.Id, Name = "foo", Phone = "12345", Email = "foo@foo" };
        var result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);
        result.IsError.ShouldBeFalse();
        reg = new Domain.Models.SellerRegistration { EventId = context.Event.Id, Name = "bar", Phone = "12345", Email = "bar@bar" };
        result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);
        result.IsError.ShouldBeFalse();
        reg = new Domain.Models.SellerRegistration { EventId = context.Event.Id, Name = "baz", Phone = "12345", Email = "baz@baz" };
        result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == Domain.Errors.SellerRegistration.LimitExceeded.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task EventExpired_CreateSellerRegistrationCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        _mockTimeProvider.GetUtcNow().Returns(context.Event.End.AddDays(1).AddSeconds(1));
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var reg = new Domain.Models.SellerRegistration { EventId = context.Event.Id, Name = "foo", Phone = "12345", Email = "foo@foo" };
        var result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == Domain.Errors.Event.Expired.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task AcceptSellerRegistrationCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new AcceptSellerRegistrationCommand { SellerRegistrationId = context.Registration.Id, ConfirmUserCallbackUrl = "http://localhost" };
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task DeleteSellerRegistrationCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new DeleteSellerRegistrationCommand { SellerRegistrationId = context.Registration.Id };
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task DeleteSellerRegistrationCommand_AfterAccept_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var acceptCommand = new AcceptSellerRegistrationCommand { SellerRegistrationId = context.Registration.Id, ConfirmUserCallbackUrl = "http://localhost" };
        var result = await sut.Handle(acceptCommand, _cancellationToken);
        result.IsError.ShouldBeFalse();
        var command = new DeleteSellerRegistrationCommand { SellerRegistrationId = context.Registration.Id };
        result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task DenySellerRegistrationCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndRegistration(scope);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new DenySellerRegistrationCommand { SellerRegistrationId = context.Registration.Id };
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task FindSellerEventByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new FindSellerEventByUserQuery(context.Seller.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task EventExpired_FindSellerEventByUserQuery_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        _mockTimeProvider.GetUtcNow().Returns(context.Event.End.AddDays(1).AddSeconds(1));
        var query = new FindSellerEventByUserQuery(context.Seller.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == Domain.Errors.Event.Expired.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task EditExpired_FindSellerEventByUserQuery_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        _mockTimeProvider.GetUtcNow().Returns(context.Event.EditArticleEnd!.Value.AddSeconds(1));
        var query = new FindSellerEventByUserQuery(context.Seller.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.EditExpired.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task OtherUser_FindSellerEventByUserQuery_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(Guid.NewGuid());

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new FindSellerEventByUserQuery(context.Seller!.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == Domain.Errors.Internal.InvalidRequest.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task CreateSellerArticleByUserCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new CreateArticleByUserCommand(context.Seller.Id, "foo", "bar", 1);

        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task MaxExceeded_CreateSellerArticleByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new CreateArticleByUserCommand(context.Seller.Id, "foo", "bar", 1);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.MaxExceeded.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task CreateSellerArticleByUserCommand_ValidateArticles_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);

        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);

        articles.Select(a => a.LabelNumber).Distinct().Count().ShouldBe(3);
        articles.Sum(a => a.Price).ShouldBe(1 + 2 + 3);
    }

    [TestMethod]
    public async Task DeleteSellerArticleByUserCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();

        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var command = new DeleteArticleByUserCommand(articles[1].Id);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var result = await sut.Handle(command, _cancellationToken);
        result.IsError.ShouldBeFalse();

        articles = await sellerArticleRepo.GetBySellerId(context.Seller.Id, _cancellationToken);
        articles.Length.ShouldBe(2);
        articles[0].LabelNumber.ShouldBe(1);
        articles[1].LabelNumber.ShouldBe(2);
    }

    [TestMethod]
    public async Task EditExpired_DeleteSellerArticleByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        _mockTimeProvider.GetUtcNow().Returns(context.Event.EditArticleEnd!.Value.AddSeconds(1));
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var command = new DeleteArticleByUserCommand(articles[0].Id);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.EditExpired.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task UpdateSellerArticleByUserCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var command = new UpdateArticleByUserCommand(articles[0].Id, "bar", "baz", 10);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
        articles = await sellerArticleRepo.GetBySellerId(context.Seller.Id, _cancellationToken);
        articles.Select(a => a.LabelNumber).Distinct().Count().ShouldBe(3);
        articles.Sum(a => a.Price).ShouldBeGreaterThan(10);
    }

    [TestMethod]
    public async Task EditExpired_UpdateSellerArticleByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        _mockTimeProvider.GetUtcNow().Returns(context.Event.EditArticleEnd!.Value.AddSeconds(1));
        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var command = new UpdateArticleByUserCommand(articles[0].Id, "bar", "baz", 10);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.EditExpired.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task FindSellerArticleByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var query = new FindArticleByUserQuery(articles[0].Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Event.Id.ShouldBe(context.Seller.EventId);
        result.Value.HasBooked.ShouldBeFalse();
    }

    [TestMethod]
    public async Task EmptyArticles_FindSellerWithEventAndArticlesByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var query = new FindSellerWithEventAndArticlesByUserQuery(context.Seller.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Event.Id.ShouldBe(context.Seller.EventId);
        result.Value.Seller.Id.ShouldBe(context.Seller.Id);
        result.Value.Articles.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task FindSellerWithEventAndArticlesByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(context.Seller!.Id, _cancellationToken);
        var query = new FindSellerWithEventAndArticlesByUserQuery(context.Seller.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Event.Id.ShouldBe(context.Seller.EventId);
        result.Value.Seller.Id.ShouldBe(context.Seller.Id);
        result.Value.Articles.Select(a => a.Article.Id).SequenceEqual(articles.Select(a => a.Id)).ShouldBeTrue();
    }

    [TestMethod]
    public async Task EmptyArticles_GetEventsWithSellerAndArticleCountByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new GetEventsWithSellerAndArticleCountByUserQuery();
        var result = await sut.Handle(query, _cancellationToken);

        result.Length.ShouldBe(1);
        result[0].Event.Id.ShouldBe(context.Seller.EventId);
        result[0].Seller.Id.ShouldBe(context.Seller.Id);
        result[0].ArticleCount.ShouldBe(0);
    }

    [TestMethod]
    public async Task GetEventsWithSellerAndArticleCountByUserQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);
        await CreateArticles(scope, context.Seller!);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new GetEventsWithSellerAndArticleCountByUserQuery();
        var result = await sut.Handle(query, _cancellationToken);

        result.Length.ShouldBe(1);
        result[0].Event.Id.ShouldBe(context.Seller.EventId);
        result[0].Seller.Id.ShouldBe(context.Seller.Id);
        result[0].ArticleCount.ShouldBe(3);
    }

    [TestMethod]
    public async Task FindSellerWithRegistrationAndArticlesQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new FindSellerWithRegistrationAndArticlesQuery(context.Registration.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Seller.Id.ShouldBe(context.Seller!.Id);
        result.Value.Registration.EventId.ShouldBe(context.Seller.EventId);
        result.Value.Articles.Length.ShouldBe(3);
    }

    [TestMethod]
    public async Task GetSellerRegistrationWithArticleCountQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new GetSellerRegistrationWithArticleCountQuery(context.Seller!.EventId);
        var result = await sut.Handle(query, _cancellationToken);

        result.Length.ShouldBe(1);
        result[0].Seller!.Id.ShouldBe(context.Seller.Id);
        result[0].ArticleCount.ShouldBe(3);
    }

    [TestMethod]
    public async Task FindRegistrationWithSellerQuery_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);

        var sellerRegRepo = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var sellerReg = await sellerRegRepo.FindBySellerId(context.Seller!.Id, _cancellationToken);
        sellerReg.IsError.ShouldBeFalse();

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var query = new FindRegistrationWithSellerQuery(sellerReg.Value.Id);
        var result = await sut.Handle(query, _cancellationToken);

        result.IsError.ShouldBeFalse();
        result.Value.Seller.ShouldNotBeNull();
    }

    [TestMethod]
    public async Task TakeOverSellerArticlesByUserCommand_IsSuccess()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        _mockTimeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow.AddYears(1));
        context = await CreateEventAndSeller(scope);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new TakeOverSellerArticlesByUserCommand(context.Seller!.Id);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeFalse();
    }

    [TestMethod]
    public async Task MaxExceeded_TakeOverSellerArticlesByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        _mockTimeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow.AddYears(1));
        context = await CreateEventAndSeller(scope);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new TakeOverSellerArticlesByUserCommand(context.Seller!.Id);
        var result = await sut.Handle(command, _cancellationToken);
        result.IsError.ShouldBeFalse();

        result = await sut.Handle(command, _cancellationToken);
        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.MaxExceeded.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task EmptyArticles_TakeOverSellerArticlesByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        _mockTimeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow.AddYears(1));
        context = await CreateEventAndSeller(scope);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new TakeOverSellerArticlesByUserCommand(context.Seller!.Id);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.Empty.Code).ShouldBeTrue();
    }

    [TestMethod]
    public async Task SoldArticles_TakeOverSellerArticlesByUserCommand_IsFailed()
    {
        await using var scope = _fixture.CreateScope();
        var context = await CreateEventAndSeller(scope);
        await CreateArticles(scope, context.Seller!);
        await CanCreateCheckout(scope, context);
        await CreateCompletedCheckout(scope, context.Seller!);
        _mockCurrentUser.Id.Returns(context.Seller!.IdentityId);

        _mockTimeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow.AddYears(1));
        context = await CreateEventAndSeller(scope);
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new TakeOverSellerArticlesByUserCommand(context.Seller!.Id);
        var result = await sut.Handle(command, _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e.Code == SellerArticle.Empty.Code).ShouldBeTrue();
    }

    private async Task CanCreateCheckout(IServiceScope scope, Context context)
    {
        var seller = context.Seller!;
        seller.CanCheckout = true;
        var handler = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var command = new UpdateSellerCommand(context.Registration.Id, seller.SellerNumber, seller.Role, seller.CanCheckout, null);
        var result = await handler.Handle(command, _cancellationToken);
        result.IsError.ShouldBeFalse();
    }

    private async Task<Guid> CreateCompletedCheckout(IServiceScope scope, Domain.Models.Seller seller)
    {
        var sut = scope.ServiceProvider.GetRequiredService<CheckoutHandler>();
        _mockCurrentUser.Id.Returns(seller.IdentityId);
        var checkoutCommand = new CreateCheckoutByUserCommand(seller.EventId);
        var checkoutResult = await sut.Handle(checkoutCommand, _cancellationToken);
        checkoutResult.IsError.ShouldBeFalse();

        var sellerArticleRepo = scope.ServiceProvider.GetRequiredService<IArticles>();
        var articles = await sellerArticleRepo.GetBySellerId(seller.Id, _cancellationToken);

        foreach (var article in articles)
        {
            var command = new CreateCheckoutArticleByUserCommand(checkoutResult.Value, article.Id);
            var result = await sut.Handle(command, _cancellationToken);
            result.IsError.ShouldBeFalse();
        }

        var completeCommand = new CompleteCheckoutByUserCommand(checkoutResult.Value);
        var completeResult = await sut.Handle(completeCommand, _cancellationToken);
        completeResult.IsError.ShouldBeFalse();

        return checkoutResult.Value;
    }

    private async Task<Context> CreateEventAndRegistration(IServiceScope scope)
    {
        var eventRepo = scope.ServiceProvider.GetRequiredService<IEvents>();
        var @event = TestData.CreateEvent(_mockTimeProvider.GetUtcNow());
        @event.Id = (await eventRepo.Create(@event, _cancellationToken)).Value;
         
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var reg = new Domain.Models.SellerRegistration { EventId = @event.Id, Name = "foo", Phone = "12345", Email = _mockUserEmail, ClothingType = [0,1], PreferredType = SellerRegistrationPreferredType.Kita };
        var result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);

        var sellerRegRepo = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var sellerReg = await sellerRegRepo.FindByEventIdAndEmail(@event.Id, _mockUserEmail, _cancellationToken);
        sellerReg.IsError.ShouldBeFalse();

        return new(sellerReg.Value, null, @event);
    }

    private async Task<Context> CreateEventAndSeller(IServiceScope scope)
    {
        var eventRepo = scope.ServiceProvider.GetRequiredService<IEvents>();
        var @event = TestData.CreateEvent(_mockTimeProvider.GetUtcNow());
        @event.Id = (await eventRepo.Create(@event, _cancellationToken)).Value;

        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        var reg = new Domain.Models.SellerRegistration { EventId = @event.Id, Name = "foo", Phone = "12345", Email = _mockUserEmail };
        var result = await sut.Handle(new CreateSellerRegistrationCommand(reg, true), _cancellationToken);

        var sellerRegRepo = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var sellerReg = await sellerRegRepo.FindByEventIdAndEmail(@event.Id, _mockUserEmail, _cancellationToken);
        sellerReg.IsError.ShouldBeFalse();

        var acceptCommand = new AcceptSellerRegistrationCommand { SellerRegistrationId = sellerReg.Value.Id, ConfirmUserCallbackUrl = "http://localhost" };
        result = await sut.Handle(acceptCommand, _cancellationToken);
        result.IsError.ShouldBeFalse();

        sellerReg = await sellerRegRepo.FindByEventIdAndEmail(@event.Id, _mockUserEmail, _cancellationToken);
        sellerReg.IsError.ShouldBeFalse();

        var sellerRepo = scope.ServiceProvider.GetRequiredService<ISellers>();
        var seller = await sellerRepo.Find(sellerReg.Value.SellerId!.Value, _cancellationToken);
        seller.IsError.ShouldBeFalse();
;
        result = await sellerRepo.Update(seller.Value.Id, seller.Value.SellerNumber, (int)seller.Value.Role, 3, seller.Value.CanCheckout, _cancellationToken);
        result.IsError.ShouldBeFalse();

        return new(sellerReg.Value, seller.Value, @event);
    }

    private async Task CreateArticles(IServiceScope scope, Domain.Models.Seller seller)
    {
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        _mockCurrentUser.Id.Returns(seller.IdentityId);

        foreach (var i in Enumerable.Range(1, 3))
        {
            var c = new CreateArticleByUserCommand(seller.Id, "foo", "bar", i);
            var r = await sut.Handle(c, _cancellationToken);
            r.IsError.ShouldBeFalse();
        }
    }
}
