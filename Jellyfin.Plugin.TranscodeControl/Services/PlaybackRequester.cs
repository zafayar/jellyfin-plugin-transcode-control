using System;
using System.Net;

namespace Jellyfin.Plugin.TranscodeControl.Services;

/// <summary>
/// Describes who is asking for playback.
/// </summary>
/// <param name="RemoteIp">The client IP.</param>
/// <param name="UserId">The user id.</param>
/// <param name="UserName">The user name.</param>
/// <param name="Client">The client application.</param>
/// <param name="DeviceName">The device name.</param>
/// <param name="DeviceId">The device id.</param>
public sealed record PlaybackRequester(IPAddress? RemoteIp, Guid UserId, string? UserName, string? Client, string? DeviceName, string? DeviceId);
