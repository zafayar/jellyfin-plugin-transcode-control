using System.Net;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.Tests;

public class IpRangeMatcherTests
{
    [Fact]
    public void Parse_ReportsInvalidEntries()
    {
        var networks = IpRangeMatcher.Parse("10.0.0.0/8, nonsense\n2001:db8::/32;192.168.1.300 ; 172.16.0.1", out var invalid);

        Assert.Equal(3, networks.Count);
        Assert.Equal(["nonsense", "192.168.1.300"], invalid);
    }

    [Theory]
    [InlineData("10.0.0.0/8", "10.20.30.40", true)]
    [InlineData("10.0.0.0/8", "11.0.0.1", false)]
    [InlineData("2001:db8::/32", "2001:db8:1::5", true)]
    [InlineData("2001:db8::/32", "2001:db9::1", false)]
    [InlineData("192.168.1.10", "192.168.1.10", true)]
    [InlineData("192.168.1.10", "::ffff:192.168.1.10", true)]
    [InlineData("", "192.168.1.10", false)]
    public void Contains(string ranges, string address, bool expected)
    {
        Assert.Equal(expected, IpRangeMatcher.Contains(ranges, IPAddress.Parse(address)));
    }
}
