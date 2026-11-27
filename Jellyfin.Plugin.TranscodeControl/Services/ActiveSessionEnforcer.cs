using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.TranscodeControl.Policy;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TranscodeControl.Services;

/// <summary>
/// Watches playback events and stops sessions that transcode in violation of the policy. This catches
/// clients that build stream URLs themselves instead of using the transcoding URL from PlaybackInfo.
/// </summary>
public sealed class ActiveSessionEnforcer : IHostedService, IDisposable
{
    private static readonly TimeSpan _handledRetention = TimeSpan.FromHours(6);

    private readonly ISessionManager _sessionManager;
    private readonly ITranscodeManager _transcodeManager;
    private readonly TranscodePolicyService _policy;
    private readonly PlaybackContextFactory _contextFactory;
    private readonly ILogger<ActiveSessionEnforcer> _logger;

    // Playback sessions already stopped, so progress events arriving before the client reacts are ignored.
    private readonly ConcurrentDictionary<string, DateTime> _handled = new(StringComparer.Ordinal);

    // What each allowed playback was last reported as. Progress events arrive every few seconds; an allowed
    // playback is logged/recorded once, and again only if its delivery changes (e.g. quality switch).
    private readonly ConcurrentDictionary<string, (TranscodeKind Kind, DateTime SeenUtc)> _reportedAllowed = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="ActiveSessionEnforcer"/> class.
    /// </summary>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="transcodeManager">The transcode manager.</param>
    /// <param name="policy">The policy service.</param>
    /// <param name="contextFactory">The context factory.</param>
    /// <param name="logger">The logger.</param>
    public ActiveSessionEnforcer(
        ISessionManager sessionManager,
        ITranscodeManager transcodeManager,
        TranscodePolicyService policy,
        PlaybackContextFactory contextFactory,
        ILogger<ActiveSessionEnforcer> logger)
    {
        _sessionManager = sessionManager;
        _transcodeManager = transcodeManager;
        _policy = policy;
        _contextFactory = contextFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStart += OnPlayback;
        _sessionManager.PlaybackProgress += OnPlayback;
        _sessionManager.PlaybackStopped += OnPlaybackStopped;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Unsubscribe();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => Unsubscribe();

    private void Unsubscribe()
    {
        _sessionManager.PlaybackStart -= OnPlayback;
        _sessionManager.PlaybackProgress -= OnPlayback;
        _sessionManager.PlaybackStopped -= OnPlaybackStopped;
    }

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e)
    {
        if (e.Session is not null)
        {
            var key = Key(e.Session, e.PlaySessionId);
            _handled.TryRemove(key, out _);
            _reportedAllowed.TryRemove(key, out _);
        }
    }

    private void OnPlayback(object? sender, PlaybackProgressEventArgs e)
    {
        try
        {
            Evaluate(e);
        }
#pragma warning disable CA1031 // Never let a policy failure surface inside Jellyfin's event dispatch.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogError(ex, "Transcode Control failed to evaluate an active session");
        }
    }

    private void Evaluate(PlaybackProgressEventArgs e)
    {
        var configuration = _policy.Configuration;
        var session = e.Session;
        if (!configuration.Enabled || !configuration.EnforceActiveSessions || session is null)
        {
            return;
        }

        var key = Key(session, e.PlaySessionId);
        if (_handled.ContainsKey(key))
        {
            return;
        }

        var item = e.Item ?? session.FullNowPlayingItem;
        var mediaSourceId = e.MediaSourceId ?? session.PlayState?.MediaSourceId;
        var source = item is null
            ? null
            : _contextFactory.GetStaticMediaSources(item).FirstOrDefault(s => string.Equals(s.Id, mediaSourceId, StringComparison.OrdinalIgnoreCase));

        var requester = new PlaybackRequester(
            ParseIp(session.RemoteEndPoint),
            session.UserId,
            session.UserName,
            session.Client,
            session.DeviceName,
            session.DeviceId);
        var context = _contextFactory.Create(requester, item, source);

        var kind = TranscodeClassifier.Classify(session.PlayState?.PlayMethod, session.TranscodingInfo, context.MediaKind);
        if (kind is null or TranscodeKind.DirectPlay)
        {
            return;
        }

        var decision = _policy.Evaluate(context);

        // The concurrency limit is only enforced when playback is negotiated; applying it here would
        // let simultaneous starts stop each other.
        bool firstOrChanged = !_reportedAllowed.TryGetValue(key, out var reported) || reported.Kind != kind.Value;
        if (_policy.IsAllowed(context, decision, kind.Value, TranscodePolicyService.StageSession, applyConcurrencyLimit: false, out var reason, reportAllowed: firstOrChanged))
        {
            _reportedAllowed[key] = (kind.Value, DateTime.UtcNow);
            if (_reportedAllowed.Count > 1000)
            {
                Prune();
            }

            return;
        }

        _reportedAllowed.TryRemove(key, out _);

        if (!_handled.TryAdd(key, DateTime.UtcNow))
        {
            return;
        }

        Prune();
        _ = StopSessionAsync(session, e.PlaySessionId, reason);
    }

    private async Task StopSessionAsync(SessionInfo session, string? playSessionId, string reason)
    {
        var configuration = _policy.Configuration;
        try
        {
            _logger.LogInformation("Stopping session {SessionId} ({Device}): {Reason}", session.Id, session.DeviceName, reason);

            if (!string.IsNullOrEmpty(session.DeviceId))
            {
                await _transcodeManager.KillTranscodingJobs(session.DeviceId, playSessionId, _ => true).ConfigureAwait(false);
            }

            await _sessionManager.SendPlaystateCommand(string.Empty, session.Id, new PlaystateRequest { Command = PlaystateCommand.Stop }, CancellationToken.None).ConfigureAwait(false);

            if (configuration.NotifyClient)
            {
                await _sessionManager.SendMessageCommand(
                    string.Empty,
                    session.Id,
                    new MessageCommand
                    {
                        Header = configuration.NotificationHeader,
                        Text = configuration.NotificationText,
                        TimeoutMs = 10_000,
                    },
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogWarning(ex, "Failed to stop session {SessionId}", session.Id);
        }
    }

    private void Prune()
    {
        var cutoff = DateTime.UtcNow - _handledRetention;
        foreach (var entry in _handled)
        {
            if (entry.Value < cutoff)
            {
                _handled.TryRemove(entry.Key, out _);
            }
        }

        // Sessions that vanished without a PlaybackStopped event.
        foreach (var entry in _reportedAllowed)
        {
            if (entry.Value.SeenUtc < cutoff)
            {
                _reportedAllowed.TryRemove(entry.Key, out _);
            }
        }
    }

    private static string Key(SessionInfo session, string? playSessionId) => session.Id + "|" + playSessionId;

    private static IPAddress? ParseIp(string? remoteEndPoint)
    {
        if (string.IsNullOrWhiteSpace(remoteEndPoint))
        {
            return null;
        }

        if (IPAddress.TryParse(remoteEndPoint, out var address))
        {
            return address;
        }

        return IPEndPoint.TryParse(remoteEndPoint, out var endPoint) ? endPoint.Address : null;
    }
}
