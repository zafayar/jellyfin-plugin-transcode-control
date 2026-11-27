using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// Parses and matches comma/newline separated lists of IP addresses and CIDR ranges.
/// </summary>
public static class IpRangeMatcher
{
    private static readonly char[] _separators = [',', ';', '\n', '\r', ' ', '\t'];

    // Rule strings change rarely; caching avoids re-parsing on every request.
    private static readonly ConcurrentDictionary<string, IReadOnlyList<IPNetwork>> _cache = new(StringComparer.Ordinal);

    /// <summary>
    /// Parses a list of IPs / CIDR ranges. Invalid entries are reported through <paramref name="invalid"/>.
    /// </summary>
    /// <param name="value">The raw list.</param>
    /// <param name="invalid">Entries that could not be parsed.</param>
    /// <returns>The parsed networks.</returns>
    public static IReadOnlyList<IPNetwork> Parse(string? value, out IReadOnlyList<string> invalid)
    {
        var networks = new List<IPNetwork>();
        var bad = new List<string>();
        foreach (var token in (value ?? string.Empty).Split(_separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Contains('/', StringComparison.Ordinal))
            {
                if (IPNetwork.TryParse(token, out var network))
                {
                    networks.Add(network);
                }
                else
                {
                    bad.Add(token);
                }
            }
            else if (IPAddress.TryParse(token, out var address))
            {
                address = Normalize(address);
                networks.Add(new IPNetwork(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128));
            }
            else
            {
                bad.Add(token);
            }
        }

        invalid = bad;
        return networks;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="address"/> falls inside any entry of <paramref name="ranges"/>.
    /// </summary>
    /// <param name="ranges">The raw list of IPs / CIDR ranges.</param>
    /// <param name="address">The address to test.</param>
    /// <returns>Whether the address is contained.</returns>
    public static bool Contains(string ranges, IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var networks = _cache.GetOrAdd(ranges, static r => Parse(r, out _));
        var normalized = Normalize(address);
        foreach (var network in networks)
        {
            if (network.Contains(normalized))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Converts IPv4-mapped IPv6 addresses (::ffff:192.168.1.10) to plain IPv4 so they match IPv4 ranges.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The normalized address.</returns>
    public static IPAddress Normalize(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }
}
