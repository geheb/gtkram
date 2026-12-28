using GtKram.Application.Tests.Fixtures;
using GtKram.Infrastructure.Database.Models;
using GtKram.Infrastructure.Database.Repositories;
using GtKram.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using DbEmailQueue = GtKram.Infrastructure.Database.Models.EmailQueue;
using DomainEmailQueue = GtKram.Domain.Models.EmailQueue;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class EmailQueueRepositoryTests
{
    private ServiceFixture _fixture = null!;
    private DateTimeOffset _now;
    private readonly CancellationToken _cancellationToken;

    public EmailQueueRepositoryTests(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        _now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = Substitute.For<TimeProvider>();
        timeProvider.GetUtcNow().Returns(_ => _now);
        _fixture.Services.AddSingleton(timeProvider);

        _fixture.Build();

        await _fixture.MigrateDb(_cancellationToken);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _fixture.DisposeAsync();
    }

    [TestMethod]
    public async Task Create_AndGetNotSent_ReturnsQueuedEmail()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var model = CreateModel();

        var createResult = await sut.Create(model, _cancellationToken);

        createResult.IsError.ShouldBeFalse();

        var pending = await sut.GetNotSent(30, _cancellationToken);

        pending.Length.ShouldBe(1);
        var item = pending[0];
        item.Id.ShouldNotBe(Guid.Empty);
        item.Recipient.ShouldBe(model.Recipient);
        item.Subject.ShouldBe(model.Subject);
        item.Body.ShouldBe(model.Body);
        item.AttachmentName.ShouldBe(model.AttachmentName);
        item.AttachmentMimeType.ShouldBe(model.AttachmentMimeType);
        item.AttachmentBlob.ShouldNotBeNull();
        item.AttachmentBlob!.SequenceEqual(model.AttachmentBlob!).ShouldBeTrue();
    }

    [TestMethod]
    public async Task UpdateSent_MarksEmailAsSentAndIncrementsVersion()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        await sut.Create(CreateModel(), _cancellationToken);
        var pending = await sut.GetNotSent(30, _cancellationToken);
        var item = pending.ShouldHaveSingleItem();

        var updateResult = await sut.UpdateSent(item.Id, _cancellationToken);

        updateResult.IsError.ShouldBeFalse();
        (await sut.GetNotSent(30, _cancellationToken)).ShouldBeEmpty();

        var repository = scope.ServiceProvider.GetRequiredService<ISqlRepository<DbEmailQueue, EmailQueueValues>>();
        var entity = await repository.SelectOne(item.Id, _cancellationToken);

        entity.ShouldNotBeNull();
        entity!.Version.ShouldBe(2);
        entity.Updated.ShouldBe(_now);
        entity.Value.Sent.ShouldBe(_now);
    }

    [TestMethod]
    public async Task UpdateSent_WhenEmailDoesNotExist_ReturnsEmailNotFound()
    {
        await using var scope = _fixture.CreateScope();
        var sut = scope.ServiceProvider.GetRequiredService<EmailQueues>();

        var result = await sut.UpdateSent(Guid.NewGuid(), _cancellationToken);

        result.IsError.ShouldBeTrue();
        result.Errors.Any(e => e == GtKram.Domain.Errors.Internal.EmailNotFound).ShouldBeTrue();
    }

    private static DomainEmailQueue CreateModel() => new()
    {
        Recipient = "recipient@example.test",
        Subject = "Subject",
        Body = "<p>Body</p>",
        AttachmentName = "event.ics",
        AttachmentMimeType = "text/calendar",
        AttachmentBlob = [1, 2, 3]
    };
}
