using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Jellyfin.Plugin.TranscodeControl.Policy;

namespace Jellyfin.Plugin.TranscodeControl.History;

/// <summary>
/// Reduces client IPs to their network before they are stored, so the history never holds full addresses.
/// </summary>
public static class IpMasker
{
    /// <summary>
    /// Masks an address: IPv4 keeps the first three octets (203.0.113.x), IPv6 keeps the /64 network.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The masked form, or <c>null</c>.</returns>
    public static string? Mask(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        address = IpRangeMatcher.Normalize(address);
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes[0]}.{bytes[1]}.{bytes[2]}.x");
        }

        for (int i = 8; i < bytes.Length; i++)
        {
            bytes[i] = 0;
        }

        return new IPAddress(bytes) + "/64";
    }
}
