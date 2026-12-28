namespace GtKram.Infrastructure.Email;

using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

internal sealed class SmtpDispatcher
{
    private readonly SmtpConnectionOptions _connectionOptions;
    private readonly Func<ISmtpClient> _clientFactory;

    public SmtpDispatcher(IOptions<SmtpConnectionOptions> options)
        : this(options, static () => new SmtpClient())
    {
    }

    internal SmtpDispatcher(IOptions<SmtpConnectionOptions> options, Func<ISmtpClient> clientFactory)
    {
        _connectionOptions = options.Value;
        _clientFactory = clientFactory;
    }

    public async Task Send(
        string recipient,
        string subject,
        string htmlMessage,
        byte[]? attachmentBlob,
        string? attachmentName,
        string? attachmentMimeType,
        CancellationToken cancellationToken)
    {
        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_connectionOptions.SenderName, _connectionOptions.SenderEmail));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;

        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = htmlMessage
        };

        if (attachmentBlob is { Length: > 0 })
        {
            var contentType = string.IsNullOrWhiteSpace(attachmentMimeType)
                ? new ContentType("application", "octet-stream")
                : ContentType.Parse(attachmentMimeType);

            bodyBuilder.Attachments.Add(
                string.IsNullOrWhiteSpace(attachmentName) ? "attachment" : attachmentName,
                attachmentBlob,
                contentType);
        }

        message.Body = bodyBuilder.ToMessageBody();

        using var client = _clientFactory();
        client.Timeout = _connectionOptions.Timeout;
        client.CheckCertificateRevocation = _connectionOptions.CheckCertificateRevocation;

        await client.ConnectAsync(
            _connectionOptions.Server,
            _connectionOptions.Port,
            _connectionOptions.SecureSocketOptions,
            cancellationToken);

        if (!string.IsNullOrEmpty(_connectionOptions.LoginName))
        {
            await client.AuthenticateAsync(
                _connectionOptions.LoginName,
                _connectionOptions.LoginPassword,
                cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
