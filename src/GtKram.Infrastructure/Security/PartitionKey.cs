using System.Net;
using System.Net.Sockets;

namespace GtKram.Infrastructure.Security;

/// <summary>
/// Creates the partition key used for rate limiting and IP blacklisting.
/// </summary>
/// <remarks>
/// IPv4 addresses use all 32 bits. IPv6 addresses are grouped by their /64 prefix
/// (the first 8 bytes) because clients normally own a whole /64 and can rotate
/// source addresses within it (e.g. privacy extensions). Partitioning by the full
/// IPv6 address would let an attacker bypass rate limits and blacklisting by simply
/// cycling addresses. IPv4-mapped IPv6 addresses are normalized to IPv4 first.
/// </remarks>
public static class PartitionKey
{
    public static string Create(IPAddress? address)
    {
        address ??= IPAddress.Loopback;
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            bytes = bytes[..8];
        }

        return Convert.ToHexString(bytes);
    }
}
