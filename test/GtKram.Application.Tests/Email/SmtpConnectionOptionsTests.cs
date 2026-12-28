using GtKram.Infrastructure;
using GtKram.Infrastructure.Email;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace GtKram.Application.Tests.Email;

[TestClass]
public sealed class SmtpConnectionOptionsTests
{
    [TestMethod]
    public void AddSmtp_BindsConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Smtp:Server"] = "smtp.example.test",
                ["Smtp:Port"] = "587",
                ["Smtp:SenderEmail"] = "no-reply@example.test",
                ["Smtp:SenderName"] = "GT Kram",
                ["Smtp:LoginName"] = "smtp-user",
                ["Smtp:LoginPassword"] = "smtp-password",
                ["Smtp:SecureSocketOptions"] = "StartTls",
                ["Smtp:Timeout"] = "12345",
                ["Smtp:CheckCertificateRevocation"] = "true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSmtp(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<SmtpConnectionOptions>>().Value;

        options.Server.ShouldBe("smtp.example.test");
        options.Port.ShouldBe(587);
        options.SenderEmail.ShouldBe("no-reply@example.test");
        options.SenderName.ShouldBe("GT Kram");
        options.LoginName.ShouldBe("smtp-user");
        options.LoginPassword.ShouldBe("smtp-password");
        options.SecureSocketOptions.ShouldBe(SecureSocketOptions.StartTls);
        options.Timeout.ShouldBe(12345);
        options.CheckCertificateRevocation.ShouldBeTrue();
    }

    [TestMethod]
    public void AddSmtp_UsesDefaults_WhenOptionalSettingsAreMissing()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Smtp:Server"] = "localhost",
                ["Smtp:Port"] = "25",
                ["Smtp:SenderEmail"] = "no-reply@localhost",
                ["Smtp:SenderName"] = "GT Kram",
                ["Smtp:LoginName"] = "",
                ["Smtp:LoginPassword"] = ""
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSmtp(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<SmtpConnectionOptions>>().Value;

        options.SecureSocketOptions.ShouldBe(SecureSocketOptions.Auto);
        options.Timeout.ShouldBe(30_000);
        options.CheckCertificateRevocation.ShouldBeFalse();
    }
}
