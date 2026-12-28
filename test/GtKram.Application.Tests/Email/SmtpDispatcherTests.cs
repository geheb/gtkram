using System.Text;
using GtKram.Infrastructure.Email;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using NSubstitute;
using Shouldly;

namespace GtKram.Application.Tests.Email;

[TestClass]
public sealed class SmtpDispatcherTests
{
    private ISmtpClient _client = null!;
    private List<MimeMessage> _sent = null!;

    [TestInitialize]
    public void Init()
    {
        _client = Substitute.For<ISmtpClient>();
        _sent = [];
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var message in _sent)
        {
            message.Dispose();
        }
    }

    [TestMethod]
    public async Task Send_BuildsHtmlMessageWithAttachment()
    {
        var dispatcher = CreateDispatcher(CreateOptions());
        var subject = "Registrierung f\u00FCr Kinderbasar & Co";
        var htmlMessage = "<html><body><p>Hallo \u00C4nnchen &amp; Co</p></body></html>";
        var attachment = Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n");

        await dispatcher.Send(
            "recipient@example.test",
            subject,
            htmlMessage,
            attachment,
            "event.ics",
            "text/calendar",
            CancellationToken.None);

        var message = _sent.ShouldHaveSingleItem();
        var from = message.From.Mailboxes.ShouldHaveSingleItem();
        from.Name.ShouldBe("GT Kram");
        from.Address.ShouldBe("no-reply@example.test");
        message.To.Mailboxes.ShouldHaveSingleItem().Address.ShouldBe("recipient@example.test");
        message.Subject.ShouldBe(subject);
        message.HtmlBody.ShouldNotBeNull();
        message.HtmlBody!.TrimEnd('\r', '\n').ShouldBe(htmlMessage);

        var part = message.Attachments.ShouldHaveSingleItem().ShouldBeAssignableTo<MimePart>();
        part.FileName.ShouldBe("event.ics");
        part.ContentType.MediaType.ShouldBe("text");
        part.ContentType.MediaSubtype.ShouldBe("calendar");

        using var stream = new MemoryStream();
        part.Content.ShouldNotBeNull();
        await part.Content!.DecodeToAsync(stream, CancellationToken.None);
        stream.ToArray().ShouldBe(attachment);
    }

    [TestMethod]
    public async Task Send_WithAttachmentAndMissingMetadata_UsesFallbacks()
    {
        var dispatcher = CreateDispatcher(CreateOptions());
        var attachment = new byte[] { 1, 2, 3 };

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            attachment,
            attachmentName: null,
            attachmentMimeType: null,
            CancellationToken.None);

        var message = _sent.ShouldHaveSingleItem();
        var part = message.Attachments.ShouldHaveSingleItem().ShouldBeAssignableTo<MimePart>();
        part.FileName.ShouldBe("attachment");
        part.ContentType.MediaType.ShouldBe("application");
        part.ContentType.MediaSubtype.ShouldBe("octet-stream");

        using var stream = new MemoryStream();
        part.Content.ShouldNotBeNull();
        await part.Content!.DecodeToAsync(stream, CancellationToken.None);
        stream.ToArray().ShouldBe(attachment);
    }

    [TestMethod]
    public async Task Send_WithoutAttachmentOrBlob_AddsNoAttachment()
    {
        var dispatcher = CreateDispatcher(CreateOptions());

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            attachmentBlob: null,
            attachmentName: "ignored.ics",
            attachmentMimeType: "text/calendar",
            CancellationToken.None);

        var message = _sent.ShouldHaveSingleItem();
        message.Attachments.ShouldBeEmpty();
    }

    [TestMethod]
    public async Task Send_SetsTimeoutAndConnectsWithConfiguredOptions()
    {
        var options = CreateOptions(SecureSocketOptions.StartTls);
        options.Server = "smtp.example.test";
        options.Port = 587;
        options.Timeout = 12_345;
        var dispatcher = CreateDispatcher(options);

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            CancellationToken.None);

        _client.Received(1).Timeout = 12_345;
        await _client.Received(1).ConnectAsync(
            "smtp.example.test",
            587,
            SecureSocketOptions.StartTls,
            Arg.Any<CancellationToken>());
        await _client.Received(1).DisconnectAsync(true, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task Send_AppliesCheckCertificateRevocationOption()
    {
        var options = CreateOptions();
        options.CheckCertificateRevocation = true;
        var dispatcher = CreateDispatcher(options);

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            CancellationToken.None);

        _client.Received(1).CheckCertificateRevocation = true;
    }

    [TestMethod]
    public async Task Send_WithLogin_AuthenticatesBeforeSending()
    {
        var options = CreateOptions();
        options.LoginName = "smtp-user";
        options.LoginPassword = "smtp-password";
        var dispatcher = CreateDispatcher(options);

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            CancellationToken.None);

        NSubstitute.Received.InOrder(() =>
        {
            _client.ConnectAsync("127.0.0.1", 25, SecureSocketOptions.None, Arg.Any<CancellationToken>());
            _client.AuthenticateAsync("smtp-user", "smtp-password", Arg.Any<CancellationToken>());
            _client.SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>());
            _client.DisconnectAsync(true, Arg.Any<CancellationToken>());
        });
        _sent.ShouldHaveSingleItem();
    }

    [TestMethod]
    public async Task Send_WithoutLogin_DoesNotAuthenticate()
    {
        var dispatcher = CreateDispatcher(CreateOptions());

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            CancellationToken.None);

        await _client.DidNotReceive().AuthenticateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _sent.ShouldHaveSingleItem();
    }

    [TestMethod]
    public async Task Send_WithInvalidCredentials_PropagatesAuthenticationException()
    {
        var options = CreateOptions();
        options.LoginName = "smtp-user";
        options.LoginPassword = "wrong-password";
        var dispatcher = CreateDispatcher(options);
        _client.AuthenticateAsync("smtp-user", "wrong-password", Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new AuthenticationException("Invalid credentials"));

        await Should.ThrowAsync<AuthenticationException>(() => dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            CancellationToken.None));

        _sent.ShouldBeEmpty();
        await _client.DidNotReceive().SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task Send_WhenConnectIsCancelled_ThrowsOperationCanceledException()
    {
        var dispatcher = CreateDispatcher(CreateOptions());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _client.ConnectAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<SecureSocketOptions>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromCanceled(ci.Arg<CancellationToken>()));

        await Should.ThrowAsync<OperationCanceledException>(() => dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            cts.Token));

        _sent.ShouldBeEmpty();
        await _client.DidNotReceive().SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task Send_PropagatesCancellationTokenToAllClientCalls()
    {
        var options = CreateOptions();
        options.LoginName = "smtp-user";
        options.LoginPassword = "smtp-password";
        var dispatcher = CreateDispatcher(options);
        using var cts = new CancellationTokenSource();

        await dispatcher.Send(
            "recipient@example.test",
            "Subject",
            "<p>Body</p>",
            null,
            null,
            null,
            cts.Token);

        await _client.Received(1).ConnectAsync("127.0.0.1", 25, SecureSocketOptions.None, cts.Token);
        await _client.Received(1).AuthenticateAsync("smtp-user", "smtp-password", cts.Token);
        await _client.Received(1).SendAsync(Arg.Any<ISendRequest>(), cts.Token);
        await _client.Received(1).DisconnectAsync(true, cts.Token);
    }

    private SmtpDispatcher CreateDispatcher(SmtpConnectionOptions options)
    {
        _client.SendAsync(Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                Capture(ci.Arg<ISendRequest>().Message);
                return new SendResult("250 OK queued", [], []);
            });
        _client.SendAsync(Arg.Any<FormatOptions>(), Arg.Any<ISendRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                Capture(ci.ArgAt<ISendRequest>(1).Message);
                return new SendResult("250 OK queued", [], []);
            });

        return new SmtpDispatcher(
            Microsoft.Extensions.Options.Options.Create(options),
            () => _client);
    }

    private void Capture(MimeMessage message)
    {
        // SMTP uses CRLF line endings regardless of the host OS (FormatOptions.Default
        // uses LF on Linux, which would alter text attachments like iCalendar files).
        var formatOptions = FormatOptions.Default.Clone();
        formatOptions.NewLineFormat = NewLineFormat.Dos;

        using var stream = new MemoryStream();
        message.WriteTo(formatOptions, stream, CancellationToken.None);
        stream.Position = 0;
        _sent.Add(MimeMessage.Load(stream));
    }

    private static SmtpConnectionOptions CreateOptions(SecureSocketOptions secureSocketOptions = SecureSocketOptions.None) => new()
    {
        Server = "127.0.0.1",
        Port = 25,
        SenderName = "GT Kram",
        SenderEmail = "no-reply@example.test",
        LoginName = "",
        LoginPassword = "",
        SecureSocketOptions = secureSocketOptions,
        Timeout = 5_000
    };
}
