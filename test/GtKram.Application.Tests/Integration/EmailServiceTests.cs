using System.Text;
using GtKram.Application.Options;
using GtKram.Application.Tests.Fixtures;
using GtKram.Domain.Models;
using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class EmailServiceTests
{
    private ServiceFixture _fixture = null!;
    private readonly CancellationToken _cancellationToken;

    public EmailServiceTests(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        _fixture.Build();

        await _fixture.MigrateDb(_cancellationToken);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _fixture.DisposeAsync();
    }

    [TestMethod]
    public async Task EnqueueChangeEmail_EscapesTemplateValuesButKeepsSubjectRaw()
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var sut = CreateService(repository);
        var user = CreateUser();
        const string callbackUrl = "https://app.example.test/confirm?id=1&token=abc";

        var result = await sut.EnqueueChangeEmail(user, callbackUrl, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var item = await GetSingleQueuedEmail(repository);
        item.Recipient.ShouldBe(user.Email);
        item.Subject.ShouldBe("E-Mail-Adresse \u00E4ndern");
        item.Subject.ShouldNotContain("&#");
        item.Body.ShouldContain("Hallo &lt;script&gt;alert(1)&lt;/script&gt;.");
        item.Body.ShouldNotContain("<script>alert(1)</script>");
        item.Body.ShouldContain("href=\"https://app.example.test/confirm?id=1&amp;token=abc\"");
        item.Body.ShouldNotContain("&amp;amp;");
        item.Body.ShouldContain("Team &lt;GT&gt; &amp; Co");
    }

    [TestMethod]
    public async Task EnqueueConfirmRegistration_EscapesTemplateValuesButKeepsSubjectRaw()
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var sut = CreateService(repository);
        var user = CreateUser();
        const string callbackUrl = "https://app.example.test/confirm?id=2&token=def";

        var result = await sut.EnqueueConfirmRegistration(user, callbackUrl, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var item = await GetSingleQueuedEmail(repository);
        item.Recipient.ShouldBe(user.Email);
        item.Subject.ShouldBe("Registrierung best\u00E4tigen");
        item.Subject.ShouldNotContain("&#");
        item.Body.ShouldContain("Hallo &lt;script&gt;alert(1)&lt;/script&gt;.");
        item.Body.ShouldNotContain("<script>alert(1)</script>");
        item.Body.ShouldContain("href=\"https://app.example.test/confirm?id=2&amp;token=def\"");
        item.Body.ShouldNotContain("&amp;amp;");
        item.Body.ShouldContain("Team &lt;GT&gt; &amp; Co");
    }

    [TestMethod]
    public async Task EnqueueResetPassword_EscapesTemplateValuesButKeepsSubjectRaw()
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var sut = CreateService(repository);
        var user = CreateUser();
        const string callbackUrl = "https://app.example.test/reset?id=3&token=ghi";

        var result = await sut.EnqueueResetPassword(user, callbackUrl, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var item = await GetSingleQueuedEmail(repository);
        item.Recipient.ShouldBe(user.Email);
        item.Subject.ShouldBe("Passwort zur\u00FCcksetzen");
        item.Subject.ShouldNotContain("&#");
        item.Body.ShouldContain("Hallo &lt;script&gt;alert(1)&lt;/script&gt;.");
        item.Body.ShouldNotContain("<script>alert(1)</script>");
        item.Body.ShouldContain("href=\"https://app.example.test/reset?id=3&amp;token=ghi\"");
        item.Body.ShouldNotContain("&amp;amp;");
        item.Body.ShouldContain("Team &lt;GT&gt; &amp; Co");
    }

    [TestMethod]
    public async Task EnqueueAcceptSeller_EscapesTemplateValuesKeepsSubjectRawAndAddsCalendarAttachment()
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var sut = CreateService(repository);
        var @event = CreateEvent("Basar <script>&", "Street <b>1</b> & Co");
        const string name = "<i>Seller</i> Name";
        const string email = "seller@example.test";

        var result = await sut.EnqueueAcceptSeller(@event, email, name, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var item = await GetSingleQueuedEmail(repository);
        item.Recipient.ShouldBe(email);
        item.Subject.ShouldBe("Registrierung zum Basar <script>&");
        item.Body.ShouldNotContain("<script>");
        item.Body.ShouldNotContain("<b>");
        item.Body.ShouldNotContain("<i>");
        item.Body.ShouldContain("Hallo &lt;i&gt;Seller&lt;/i&gt;.");
        item.Body.ShouldContain("Basar &lt;script&gt;&amp;");
        item.Body.ShouldContain("Street &lt;b&gt;1&lt;/b&gt; &amp; Co");
        item.Body.ShouldContain("https://app.example.test/?a=1&amp;b=2");
        item.Body.ShouldNotContain("&amp;amp;");
        item.Body.ShouldContain("Team &lt;GT&gt; &amp; Co");
        item.AttachmentName.ShouldBe("event.ics");
        item.AttachmentMimeType.ShouldBe("text/calendar");
        item.AttachmentBlob.ShouldNotBeNull();
        var ics = Encoding.UTF8.GetString(item.AttachmentBlob!);
        ics.ShouldContain("BEGIN:VCALENDAR");
        ics.ShouldContain("SUMMARY:Abholung der Etiketten");
    }

    [TestMethod]
    public async Task EnqueueDenySeller_EscapesTemplateValuesButKeepsSubjectRaw()
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var sut = CreateService(repository);
        var @event = CreateEvent("Basar <script>&", "Street <b>1</b> & Co");
        const string name = "<i>Seller</i> Name";
        const string email = "seller@example.test";

        var result = await sut.EnqueueDenySeller(@event, email, name, _cancellationToken);

        result.IsError.ShouldBeFalse();
        var item = await GetSingleQueuedEmail(repository);
        item.Recipient.ShouldBe(email);
        item.Subject.ShouldBe("Registrierung zum Basar <script>&");
        item.Body.ShouldNotContain("<script>");
        item.Body.ShouldNotContain("<b>");
        item.Body.ShouldNotContain("<i>");
        item.Body.ShouldContain("Hallo &lt;i&gt;Seller&lt;/i&gt;.");
        item.Body.ShouldContain("Basar &lt;script&gt;&amp;");
        item.Body.ShouldContain("Street &lt;b&gt;1&lt;/b&gt; &amp; Co");
        item.Body.ShouldContain("Team &lt;GT&gt; &amp; Co");
        item.AttachmentBlob.ShouldBeNull();
        item.AttachmentName.ShouldBeNull();
        item.AttachmentMimeType.ShouldBeNull();
    }

    private static EmailService CreateService(EmailQueues repository)
    {
        var appSettings = new AppSettings
        {
            PublicUrl = "https://app.example.test/?a=1&b=2",
            Title = "GT Kram",
            HeaderTitle = "GT Kram",
            Organizer = "Team <GT> & Co",
            RegisterRulesUrl = "https://app.example.test/rules"
        };

        return new EmailService(
            repository,
            Microsoft.Extensions.Options.Options.Create(appSettings),
            Microsoft.Extensions.Options.Options.Create(new ConfirmEmailDataProtectionTokenProviderOptions
            {
                TokenLifespan = TimeSpan.FromDays(5)
            }),
            Microsoft.Extensions.Options.Options.Create(new DataProtectionTokenProviderOptions
            {
                TokenLifespan = TimeSpan.FromHours(2)
            }));
    }

    private static User CreateUser() => new()
    {
        Id = Guid.NewGuid(),
        Name = "<script>alert(1)</script> Mustermann",
        Email = "user@example.test",
        Roles = []
    };

    private static Event CreateEvent(string name, string address)
    {
        var start = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.FromHours(2));

        return new Event
        {
            Name = name,
            Address = address,
            MaxSellers = 10,
            Start = start,
            End = start.AddHours(3),
            RegisterStart = start.AddDays(-10),
            RegisterEnd = start.AddDays(-1),
            EditArticleEnd = start.AddDays(-2),
            PickUpLabelsStart = start.AddHours(1),
            PickUpLabelsEnd = start.AddHours(2)
        };
    }

    private async Task<Domain.Models.EmailQueue> GetSingleQueuedEmail(EmailQueues repository)
    {
        var pending = await repository.GetNotSent(30, _cancellationToken);
        return pending.ShouldHaveSingleItem();
    }
}
