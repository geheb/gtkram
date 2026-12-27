using System.IO.Hashing;
using System.Net;
using System.Text;

namespace GtKram.Infrastructure.Security;

public static class PartitonKey
{
    public static string Create(IPAddress? address, string? userAgent)
    {
        address ??= IPAddress.Loopback;
        var addr = address.GetAddressBytes();
        var id = userAgent is null
            ? []
            : XxHash64.Hash(Encoding.UTF8.GetBytes(userAgent));

        return Convert.ToHexStringLower([.. addr, .. id]);
    }
}
