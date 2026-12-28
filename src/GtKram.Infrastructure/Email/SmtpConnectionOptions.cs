namespace GtKram.Infrastructure.Email;

using MailKit.Security;

internal sealed class SmtpConnectionOptions
{
    public required string Server { get; set; }
    public int Port { get; set; }
    public required string SenderEmail { get; set; }
    public required string SenderName { get; set; }
    public required string LoginName { get; set; }
    public required string LoginPassword { get; set; }
    public SecureSocketOptions SecureSocketOptions { get; set; } = SecureSocketOptions.Auto;
    public int Timeout { get; set; } = 30_000;
    public bool CheckCertificateRevocation { get; set; }
}
