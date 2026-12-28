using GtKram.Application.Tests.Fixtures;
using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using GtKram.Infrastructure.Worker;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using NSubstitute;
using Shouldly;
using DomainEmailQueue = GtKram.Domain.Models.EmailQueue;

namespace GtKram.Application.Tests.Integration;

[TestClass]
public sealed class HostedWorkerTests
{
    private ServiceFixture _fixture = null!;
    private ISmtpClient _client = null!;
    private List<MimeMessage> _sent = null!;
    private HostedWorker _sut = null!;
    private int _remainingSendFailures;
    private readonly CancellationToken _cancellationToken;

    public HostedWorkerTests(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _client = Substitute.For<ISmtpClient>();
        _sent = [];
        _remainingSendFailures = 0;

        _client.SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci => OnSend(ci.Arg<ISendRequest>().Message));
        _client.SendAsync(Arg.Any<FormatOptions>(), Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci => OnSend(ci.ArgAt<ISendRequest>(1).Message));

        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        var options = new SmtpConnectionOptions
        {
            Server = "smtp.example.test",
            Port = 25,
            SenderName = "GT Kram",
            SenderEmail = "no-reply@example.test",
            LoginName = "",
            LoginPassword = "",
            SecureSocketOptions = SecureSocketOptions.None,
            Timeout = 5_000
        };
        var dispatcher = new SmtpDispatcher(
            Microsoft.Extensions.Options.Options.Create(options),
            () => _client);
        _fixture.Services.AddSingleton(dispatcher);

        _fixture.Build();

        await _fixture.MigrateDb(_cancellationToken);

        _sut = new HostedWorker(
            NullLogger<HostedWorker>.Instance,
            _fixture.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        foreach (var message in _sent)
        {
            message.Dispose();
        }

        await _fixture.DisposeAsync();
    }

    [TestMethod]
    public async Task HandleEmails_SendsQueuedEmailAndMarksItAsSent()
    {
        await QueueEmail("Subject", "<p>Body</p>");

        await _sut.HandleEmails(_cancellationToken);

        await _client.Received(1).SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>());
        var message = _sent.ShouldHaveSingleItem();
        message.To.Mailboxes.ShouldHaveSingleItem().Address.ShouldBe("recipient@example.test");
        message.Subject.ShouldBe("Subject");
        message.HtmlBody.ShouldNotBeNull();
        message.HtmlBody!.TrimEnd('\r', '\n').ShouldBe("<p>Body</p>");

        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        (await repository.GetNotSent(30, _cancellationToken)).ShouldBeEmpty();
    }

    [TestMethod]
    public async Task HandleEmails_OnSendFailure_LeavesEmailPendingAndContinues()
    {
        _remainingSendFailures = 1;
        await QueueEmail("First", "<p>First</p>");
        await QueueEmail("Second", "<p>Second</p>");

        await _sut.HandleEmails(_cancellationToken);

        var message = _sent.ShouldHaveSingleItem();
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var pending = await repository.GetNotSent(30, _cancellationToken);
        var remaining = pending.ShouldHaveSingleItem();
        remaining.Subject.ShouldNotBe(message.Subject);
        new[] { message.Subject, remaining.Subject }.Order().ShouldBe(["First", "Second"]);
    }

    [TestMethod]
    public async Task HandleEmails_WhenCancelled_ThrowsOperationCanceledException()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.ConnectAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<SecureSocketOptions>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                entered.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, ci.Arg<CancellationToken>());
            });
        await QueueEmail("Subject", "<p>Body</p>");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        var task = _sut.HandleEmails(cts.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => task);

        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        (await repository.GetNotSent(30, _cancellationToken)).ShouldHaveSingleItem();
    }

    private SendResult OnSend(MimeMessage message)
    {
        if (_remainingSendFailures > 0)
        {
            _remainingSendFailures--;
            throw new InvalidOperationException("Simulated send failure");
        }

        using var stream = new MemoryStream();
        message.WriteTo(stream, CancellationToken.None);
        stream.Position = 0;
        _sent.Add(MimeMessage.Load(stream));
        return new SendResult("250 OK queued", [], []);
    }

    private async Task QueueEmail(string subject, string body)
    {
        await using var scope = _fixture.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var result = await repository.Create(new DomainEmailQueue
        {
            Recipient = "recipient@example.test",
            Subject = subject,
            Body = body
        }, _cancellationToken);
        result.IsError.ShouldBeFalse();
    }
}
