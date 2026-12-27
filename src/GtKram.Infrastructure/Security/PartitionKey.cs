using System.Net;

namespace GtKram.Infrastructure.Security;

public static class PartitionKey
{
    public static string Create(IPAddress? address)
    {
        address ??= IPAddress.Loopback;
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return Convert.ToHexString(address.GetAddressBytes());
    }
}
