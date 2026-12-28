namespace GtKram.Infrastructure.Security;

public sealed class IpReputationCheckerOptions
{
    public string[] Servers { get; set; } = ["zen.spamhaus.org", "bl.blocklist.de"];

    /// <summary>
    /// Timeout per DNS query. Kept short because lookups can happen on the request path.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Number of retries per DNS query. 0 means a single attempt per server.
    /// </summary>
    public int Retries { get; set; } = 0;

    /// <summary>
    /// Cache duration for failed lookups (fail-open). Kept short so a temporary DNS outage
    /// does not keep disabling the reputation check for long, while avoiding repeated queries.
    /// </summary>
    public TimeSpan ErrorCacheDuration { get; set; } = TimeSpan.FromMinutes(30);
}
