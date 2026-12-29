using ErrorOr;
using GtKram.Application.Options;
using GtKram.Application.Services;
using GtKram.Application.Tests.Fixtures;
using GtKram.Application.UseCases.Bazaar.Commands;
using GtKram.Application.UseCases.Bazaar.Handlers;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using DomainEmailQueue = GtKram.Domain.Models.EmailQueue;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class SendSellerHasNoArticlesTests
{
    private const string _sellerEmail = "seller@example.test";
    private readonly CancellationToken _cancellationToken;
    private ServiceFixture _fixture = null!;
    private TimeProvider _mockTimeProvider = null!;
    private DateTimeOffset _now;
    private ICurrentUser _mockCurrentUser = null!;

    public SendSellerHasNoArticlesTests(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        _mockTimeProvider = Substitute.For<TimeProvider>();
        _mockTimeProvider.GetUtcNow().Returns(_ => _now);
        _fixture.Services.AddSingleton(_mockTimeProvider);
        _mockCurrentUser = Substitute.For<ICurrentUser>();
        _mockCurrentUser.Id.Returns(Guid.Empty);
        _fixture.Services.AddScoped(_ => _mockCurrentUser);

        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AppSettings()
        {
            HeaderTitle = "Header",
            Organizer = "Organizer",
            PublicUrl = "http://localhost",
            Title = "Title",
            RegisterRulesUrl = "http://localhost"
        }));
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
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _fixture.DisposeAsync();
    }

    [TestMethod]
    public async Task SendsReminderToAcceptedSellerWithoutArticles()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10));
        var (_, seller) = await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        var email = await GetSingleEmail(scope);
        email.Recipient.ShouldBe(_sellerEmail);
        email.Subject.ShouldBe($"Teilnahme am {@event.Name}");

        var updatedSeller = (await scope.ServiceProvider.GetRequiredService<ISellers>().Find(seller!.Id, _cancellationToken)).Value;
        updatedSeller.LastArticleReminder.ShouldNotBeNull();
        updatedSeller.LastArticleReminder!.Value.ToUniversalTime().ShouldBe(_now);
    }

    [TestMethod]
    public async Task ExactlyThreeWeeksBeforeStart_SendsReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(21));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldHaveSingleItem();
    }

    [TestMethod]
    public async Task BeforeThreeWeekWindow_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(21).AddMinutes(1));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task ThreeWeekWindowIsBasedOnEditArticleEnd()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(40), editArticleEnd: _now.AddDays(10));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldHaveSingleItem();
    }

    [TestMethod]
    public async Task BeforeThreeWeekWindowOfEditArticleEnd_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(40), editArticleEnd: _now.AddDays(21).AddMinutes(1));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task AfterEditArticleEnd_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10), editArticleEnd: _now.AddSeconds(-1));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task EventStarted_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddSeconds(-1), registerEnd: _now.AddDays(-2));
        await CreateRegistration(scope, @event, accepted: true);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task SellerWithArticles_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10));
        var (_, seller) = await CreateRegistration(scope, @event, accepted: true);

        var articleResult = await scope.ServiceProvider.GetRequiredService<IArticles>().Create(new Article
        {
            SellerId = seller!.Id,
            Name = "Artikel",
            Size = "128",
            Price = 5
        }, _cancellationToken);
        articleResult.IsError.ShouldBeFalse();

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task UnacceptedSeller_DoesNotSendReminder()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10));
        await CreateRegistration(scope, @event, accepted: false);

        var result = await SendCommand(scope);

        result.IsError.ShouldBeFalse();
        (await GetEmails(scope)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HonorsWeeklyInterval()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(21));
        await CreateRegistration(scope, @event, accepted: true);

        await SendCommand(scope);
        (await GetEmails(scope)).ShouldHaveSingleItem();

        _now = _now.AddDays(7).AddSeconds(-1);
        await SendCommand(scope);
        (await GetEmails(scope)).ShouldHaveSingleItem();

        _now = _now.AddSeconds(1);
        await SendCommand(scope);
        (await GetEmails(scope)).Count().ShouldBe(2);
    }

    [TestMethod]
    public async Task GetZeroCountBySellerId_ReturnsOnlySellersWithoutArticles()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10));
        var (_, sellerWithArticle) = await CreateRegistration(scope, @event, accepted: true, email: "with@example.test", name: "with");
        var (_, sellerWithoutArticle) = await CreateRegistration(scope, @event, accepted: true, email: "without@example.test", name: "without");

        var articles = scope.ServiceProvider.GetRequiredService<IArticles>();
        var createResult = await articles.Create(new Article
        {
            SellerId = sellerWithArticle!.Id,
            Name = "Artikel",
            Size = "128",
            Price = 5
        }, _cancellationToken);
        createResult.IsError.ShouldBeFalse();

        var result = await articles.GetZeroCountBySellerId(
            [sellerWithArticle.Id, sellerWithoutArticle!.Id],
            _cancellationToken);

        result.ShouldBe([sellerWithoutArticle.Id]);
    }

    [TestMethod]
    public async Task UpdateLastArticleReminder_PersistsTimestamp()
    {
        await using var scope = _fixture.CreateScope();
        var @event = await CreateEvent(scope, _now.AddDays(10));
        var (_, seller) = await CreateRegistration(scope, @event, accepted: true);
        var sellers = scope.ServiceProvider.GetRequiredService<ISellers>();

        var result = await sellers.UpdateLastArticleReminder(seller!.Id, _now, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var updatedSeller = (await sellers.Find(seller.Id, _cancellationToken)).Value;
        updatedSeller.LastArticleReminder.ShouldNotBeNull();
        updatedSeller.LastArticleReminder!.Value.ToUniversalTime().ShouldBe(_now);
    }

    private async Task<ErrorOr<Success>> SendCommand(IServiceScope scope)
    {
        var sut = scope.ServiceProvider.GetRequiredService<SellerHandler>();
        return await sut.Handle(new SendSellerHasNoArticlesCommand(), _cancellationToken);
    }

    private async Task<DomainEmailQueue[]> GetEmails(IServiceScope scope)
    {
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        return await repository.GetNotSent(100, _cancellationToken);
    }

    private async Task<DomainEmailQueue> GetSingleEmail(IServiceScope scope)
    {
        var emails = await GetEmails(scope);
        return emails.ShouldHaveSingleItem();
    }

    private async Task<Event> CreateEvent(
        IServiceScope scope,
        DateTimeOffset start,
        DateTimeOffset? registerEnd = null,
        DateTimeOffset? editArticleEnd = null)
    {
        var repository = scope.ServiceProvider.GetRequiredService<IEvents>();
        var @event = new Event
        {
            Name = "Kinderbasar",
            Address = "Musterstraße 1",
            MaxSellers = 10,
            Start = start,
            End = start.AddHours(8),
            RegisterStart = _now.AddDays(-30),
            RegisterEnd = registerEnd ?? _now.AddDays(-1),
            EditArticleEnd = editArticleEnd ?? start,
            PickUpLabelsStart = start.AddDays(-1),
            PickUpLabelsEnd = start.AddDays(-1).AddHours(2)
        };

        var result = await repository.Create(@event, _cancellationToken);
        result.IsError.ShouldBeFalse();
        @event.Id = result.Value;
        return @event;
    }

    private async Task<(SellerRegistration Registration, Seller? Seller)> CreateRegistration(
        IServiceScope scope,
        Event @event,
        bool accepted,
        string email = _sellerEmail,
        string name = "foo")
    {
        var registrationRepository = scope.ServiceProvider.GetRequiredService<ISellerRegistrations>();
        var sellerRepository = scope.ServiceProvider.GetRequiredService<ISellers>();
        var users = scope.ServiceProvider.GetRequiredService<IUsers>();

        var registration = new SellerRegistration
        {
            EventId = @event.Id,
            Email = email,
            Name = name,
            Phone = "12345",
            PreferredType = SellerRegistrationPreferredType.Kita
        };

        var createRegistrationResult = await registrationRepository.Upsert(registration, _cancellationToken);
        createRegistrationResult.IsError.ShouldBeFalse();
        var registrationId = createRegistrationResult.Value;

        var userResult = await users.Create(name, email, [UserRoleType.Seller], _cancellationToken);
        userResult.IsError.ShouldBeFalse();

        var seller = new Seller
        {
            EventId = @event.Id,
            IdentityId = userResult.Value,
            Role = SellerRole.Standard,
            MaxArticleCount = SellerRole.Standard.GetMaxArticleCount()
        };
        var createSellerResult = await sellerRepository.Create(seller, _cancellationToken);
        createSellerResult.IsError.ShouldBeFalse();
        seller.Id = createSellerResult.Value;

        var updateSellerIdResult = await registrationRepository.UpdateSellerId(registrationId, seller.Id, _cancellationToken);
        updateSellerIdResult.IsError.ShouldBeFalse();
        var updateAcceptedResult = await registrationRepository.UpdateIsAccepted(registrationId, accepted, _cancellationToken);
        updateAcceptedResult.IsError.ShouldBeFalse();

        var savedRegistration = await registrationRepository.Find(registrationId, _cancellationToken);
        savedRegistration.IsError.ShouldBeFalse();
        var savedSeller = accepted
            ? (await sellerRepository.Find(seller.Id, _cancellationToken)).Value
            : null;

        return (savedRegistration.Value, savedSeller);
    }
}
