using GtKram.Application.Options;
using GtKram.Application.Services;
using GtKram.Application.Tests.Fixtures;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web;

namespace GtKram.Application.Tests.Integration;

public abstract class UserIntegrationTestBase
{
    protected ServiceFixture _fixture = null!;
    protected ICurrentUser _currentUser = null!;
    protected IEmailValidator _emailValidator = null!;
    protected CancellationToken _cancellationToken;

    protected UserIntegrationTestBase(TestContext context)
    {
        _cancellationToken = context.CancellationToken;
    }

    [TestInitialize]
    public async Task Init()
    {
        _fixture = new(await PostgresFixture.Instance.CreateDatabase());

        _currentUser = Substitute.For<ICurrentUser>();
        _fixture.Services.AddScoped(_ => _currentUser);

        _emailValidator = Substitute.For<IEmailValidator>();
        _emailValidator.Validate(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _fixture.Services.AddScoped(_ => _emailValidator);

        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AppSettings
        {
            HeaderTitle = "Header",
            Organizer = "Organizer",
            PublicUrl = "https://example.test",
            RegisterRulesUrl = "https://example.test",
            Title = "GT Kram"
        }));
        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ConfirmEmailDataProtectionTokenProviderOptions()));
        _fixture.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new DataProtectionTokenProviderOptions()));
        _fixture.Services.AddLogging();
        _fixture.Services.AddHttpContextAccessor();
        _fixture.Services
            .AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddApplicationCookie();
        _fixture.Services.AddScoped<IUserAuthenticator, UserAuthenticator>();
        _fixture.Services.AddScoped<IEmailService, EmailService>();

        _fixture.Build();

        await _fixture.MigrateDb(_cancellationToken);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await _fixture.DisposeAsync();
    }

    protected async Task<Guid> CreateUserAsync(
        IServiceProvider services,
        string name,
        string email,
        UserRoleType[] roles,
        string? password = null,
        bool isEmailConfirmed = true)
    {
        var users = services.GetRequiredService<IUsers>();
        var result = await users.Create(name, email, roles, _cancellationToken);
        result.IsError.ShouldBeFalse();

        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var identity = await userManager.FindByIdAsync(result.Value.ToString());
        identity.ShouldNotBeNull();

        if (password is not null)
        {
            (await userManager.AddPasswordAsync(identity!, password)).Succeeded.ShouldBeTrue();
        }

        if (isEmailConfirmed)
        {
            identity!.Value.IsEmailConfirmed = true;
            (await userManager.UpdateAsync(identity)).Succeeded.ShouldBeTrue();
        }

        return result.Value;
    }

    protected async Task<string> GetSecurityStampAsync(IServiceProvider services, Guid id)
    {
        var userManager = services.GetRequiredService<UserManager<Infrastructure.Database.Models.Identity>>();
        var user = await userManager.FindByIdAsync(id.ToString());
        user.ShouldNotBeNull();
        return (await userManager.GetSecurityStampAsync(user!))!;
    }

    protected async Task<EmailQueue[]> GetQueuedEmailsAsync(IServiceProvider services)
    {
        var repository = services.GetRequiredService<EmailQueues>();
        return await repository.GetNotSent(30, _cancellationToken);
    }

    protected async Task<EmailQueue> GetSingleQueuedEmailAsync(IServiceProvider services)
    {
        var emails = await GetQueuedEmailsAsync(services);
        return emails.ShouldHaveSingleItem();
    }

    protected static Uri ExtractCallbackUrl(string body)
    {
        var match = Regex.Match(body, "href=\"([^\"]+)\"");
        match.Success.ShouldBeTrue();
        return new Uri(WebUtility.HtmlDecode(match.Groups[1].Value));
    }

    protected static string? GetQueryValue(Uri uri, string key) =>
        HttpUtility.ParseQueryString(uri.Query)[key];

    protected static string GenerateTotp(string base32Key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        var keyBytes = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var c in base32Key.TrimEnd('=').ToUpperInvariant())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                keyBytes.Add((byte)(buffer >> bits));
            }
        }

        var timestep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, timestep);

        using var hmac = new HMACSHA1(keyBytes.ToArray());
        var hash = hmac.ComputeHash(counter);
        var offset = hash[^1] & 0x0f;
        var code = ((hash[offset] & 0x7f) << 24
            | hash[offset + 1] << 16
            | hash[offset + 2] << 8
            | hash[offset + 3]) % 1_000_000;
        return code.ToString("D6");
    }
}
