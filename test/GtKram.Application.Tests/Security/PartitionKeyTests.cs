using System.Net;
using GtKram.Infrastructure.Security;
using Shouldly;

namespace GtKram.Application.Tests.Security;

[TestClass]
public sealed class PartitionKeyTests
{
    [TestMethod]
    public void Create_WithNull_ReturnsLoopbackKey()
    {
        PartitionKey.Create(null).ShouldBe("7F000001");
    }

    [TestMethod]
    public void Create_WithIPv4_ReturnsHexAddress()
    {
        PartitionKey.Create(IPAddress.Parse("192.168.1.10")).ShouldBe("C0A8010A");
    }

    [TestMethod]
    public void Create_WithIPv4MappedIPv6_ReturnsMappedIPv4Key()
    {
        PartitionKey.Create(IPAddress.Parse("::ffff:192.168.1.10")).ShouldBe("C0A8010A");
    }

    [TestMethod]
    public void Create_WithIPv6_ReturnsHexAddress()
    {
        PartitionKey.Create(IPAddress.IPv6Loopback).ShouldBe("00000000000000000000000000000001");
    }

    [TestMethod]
    public void Create_WithIPv4AndMappedIPv6_ReturnsSameKey()
    {
        var ipv4 = PartitionKey.Create(IPAddress.Parse("10.0.0.1"));
        var mapped = PartitionKey.Create(IPAddress.Parse("::ffff:10.0.0.1"));

        mapped.ShouldBe(ipv4);
    }
}
