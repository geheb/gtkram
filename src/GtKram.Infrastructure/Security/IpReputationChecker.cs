namespace GtKram.Infrastructure.Security;

using DnsClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

internal sealed class IpReputationChecker
{
    private static readonly string _prefix = Guid.NewGuid().ToString("N")[..8];
    private static readonly string[] _defaultServers = ["zen.spamhaus.org", "bl.blocklist.de"];
    private static readonly TimeSpan _cleanCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan _listedCacheDuration = TimeSpan.FromHours(6);
    private static readonly TimeSpan _noMxCacheDuration = TimeSpan.FromHours(12);
    private static readonly QueryType[] _addressQueryTypes = [QueryType.A, QueryType.AAAA];

    private readonly ILookupClient _lookupClient;
    private readonly ILogger<IpReputationChecker> _logger;
    private readonly IMemoryCache _memoryCache;
    private readonly IpReputationCheckerOptions _options;
    private readonly string[] _servers;

    public IpReputationChecker(
        ILogger<IpReputationChecker> logger,
        IMemoryCache memoryCache,
        IOptions<IpReputationCheckerOptions> options)
        : this(logger, memoryCache, CreateLookupClient(options.Value), options.Value)
    {
    }

    internal IpReputationChecker(
        ILogger<IpReputationChecker> logger,
        IMemoryCache memoryCache,
        ILookupClient lookupClient,
        IpReputationCheckerOptions options)
    {
        _logger = logger;
        _memoryCache = memoryCache;
        _lookupClient = lookupClient;
        _options = options;
        _servers = options.Servers is { Length: > 0 } ? options.Servers : _defaultServers;
    }

    private static ILookupClient CreateLookupClient(IpReputationCheckerOptions options)
    {
        var clientOptions = new LookupClientOptions
        {
            UseCache = true,
            Timeout = options.Timeout,
            Retries = options.Retries,
            ThrowDnsErrors = true
        };
        return new LookupClient(clientOptions);
    }

    public async Task<bool> IsListed(IPAddress address, CancellationToken cancellationToken)
    {
        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        var key = _prefix + address;
        if (_memoryCache.TryGetValue(key, out bool isListed))
        {
            return isListed;
        }

        cancellationToken.ThrowIfCancellationRequested();

        string ipAddressReversed;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var expand = string.Concat(address.GetAddressBytes().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
            ipAddressReversed = string.Join('.', expand.ToCharArray().Reverse());
        }
        else
        {
            ipAddressReversed = string.Join(".", address.GetAddressBytes().Reverse());
        }

        var hasError = false;
        foreach (var server in _servers)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var querydns = ipAddressReversed + "." + server;
                var response = await _lookupClient.QueryAsync(querydns, QueryType.A, cancellationToken: cancellationToken);

                if (response.HasError)
                {
                    hasError = true;
                    _logger.LogWarning(
                        "IP reputation lookup for {Address} at {Server} failed: {Error}",
                        address, server, response.ErrorMessage);
                    continue;
                }

                if (!response.Answers.ARecords().Any(e => e.Address.ToString().StartsWith("127.0.0.", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }
            catch (DnsResponseException ex) when (ex.Code == DnsResponseCode.NotExistentDomain)
            {
                // NXDOMAIN is the normal response for an address that is not listed.
                continue;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                hasError = true;
                _logger.LogWarning(ex, "IP reputation lookup for {Address} at {Server} failed", address, server);
                continue;
            }

            _logger.LogInformation("Address {Address} is listed at {Server}", address, server);
            _memoryCache.Set(key, true, DateTimeOffset.UtcNow.Add(_listedCacheDuration));
            return true;
        }

        _memoryCache.Set(
            key,
            false,
            DateTimeOffset.UtcNow.Add(hasError ? _options.ErrorCacheDuration : _cleanCacheDuration));
        return false;
    }

    public async Task<bool> IsListedMx(string domain, CancellationToken cancellationToken)
    {
        var key = _prefix + domain;

        if (_memoryCache.TryGetValue(key, out bool isListed))
        {
            return isListed;
        }

        cancellationToken.ThrowIfCancellationRequested();

        IDnsQueryResponse response;
        try
        {
            response = await _lookupClient.QueryAsync(domain, QueryType.MX, cancellationToken: cancellationToken);
        }
        catch (DnsResponseException ex) when (ex.Code == DnsResponseCode.NotExistentDomain)
        {
            _memoryCache.Set(key, false, DateTimeOffset.UtcNow.Add(_options.ErrorCacheDuration));
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MX lookup for {Domain} failed", domain);
            _memoryCache.Set(key, false, DateTimeOffset.UtcNow.Add(_options.ErrorCacheDuration));
            return false;
        }

        if (response.HasError)
        {
            _logger.LogWarning("MX lookup for {Domain} failed: {Error}", domain, response.ErrorMessage);
            _memoryCache.Set(key, false, DateTimeOffset.UtcNow.Add(_options.ErrorCacheDuration));
            return false;
        }

        // do not trust server without mx
        if (response.Answers.Count < 1)
        {
            _memoryCache.Set(key, true, DateTimeOffset.UtcNow.Add(_noMxCacheDuration));
            return true;
        }

        var hasError = false;
        foreach (var answer in response.Answers.MxRecords())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var host = answer.Exchange.Value.TrimEnd('.');
            if (host.Length == 0)
            {
                continue;
            }

            var (addressList, hostHasError) = await LookupHostAddressesAsync(host, cancellationToken);
            hasError |= hostHasError;

            foreach (var addr in addressList)
            {
                if (await IsListed(addr, cancellationToken))
                {
                    _memoryCache.Set(key, true, DateTimeOffset.UtcNow.Add(_listedCacheDuration));
                    return true;
                }
            }
        }

        _memoryCache.Set(
            key,
            false,
            DateTimeOffset.UtcNow.Add(hasError ? _options.ErrorCacheDuration : _cleanCacheDuration));
        return false;
    }

    private async Task<(IPAddress[] Addresses, bool HasError)> LookupHostAddressesAsync(
        string host,
        CancellationToken cancellationToken)
    {
        var addresses = new List<IPAddress>();
        var hasError = false;

        foreach (var queryType in _addressQueryTypes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var response = await _lookupClient.QueryAsync(host, queryType, cancellationToken: cancellationToken);
                if (response.HasError)
                {
                    hasError = true;
                    _logger.LogWarning(
                        "Address lookup for {Host} ({QueryType}) failed: {Error}",
                        host, queryType, response.ErrorMessage);
                    continue;
                }

                if (queryType == QueryType.A)
                {
                    addresses.AddRange(response.Answers.ARecords().Select(r => r.Address));
                }
                else
                {
                    addresses.AddRange(response.Answers.AaaaRecords().Select(r => r.Address));
                }
            }
            catch (DnsResponseException ex) when (ex.Code == DnsResponseCode.NotExistentDomain)
            {
                hasError = true;
                break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                hasError = true;
                _logger.LogWarning(ex, "Address lookup for {Host} ({QueryType}) failed", host, queryType);
            }
        }

        return (addresses.ToArray(), hasError);
    }
}
