using System;
using System.Linq;
using Jellyfin.Plugin.TranscodeControl.Configuration;
using Jellyfin.Plugin.TranscodeControl.History;
using Jellyfin.Plugin.TranscodeControl.Policy;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TranscodeControl.Services;

/// <summary>
/// Applies the rule engine using live server state (configuration, running transcodes) and logs decisions.
/// </summary>
public class TranscodePolicyService
{
    /// <summary>
    /// Stage name for decisions made when playback is negotiated.
    /// </summary>
    public const string StagePlaybackInfo = "PlaybackInfo";

    /// <summary>
    /// Stage name for decisions made by the active session enforcer.
    /// </summary>
    public const string StageSession = "Session";

    private readonly IPolicyConfigurationProvider _configurationProvider;
    private readonly ISessionManager _sessionManager;
    private readonly HistoryRecorder _recorder;
    private readonly ILogger<TranscodePolicyService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TranscodePolicyService"/> class.
    /// </summary>
    /// <param name="configurationProvider">The configuration provider.</param>
    /// <param name="sessionManager">The session manager.</param>
    /// <param name="recorder">The history recorder.</param>
    /// <param name="logger">The logger.</param>
    public TranscodePolicyService(IPolicyConfigurationProvider configurationProvider, ISessionManager sessionManager, HistoryRecorder recorder, ILogger<TranscodePolicyService> logger)
    {
        _configurationProvider = configurationProvider;
        _sessionManager = sessionManager;
        _recorder = recorder;
        _logger = logger;
    }

    /// <summary>
    /// Gets the current configuration.
    /// </summary>
    public PluginConfiguration Configuration => _configurationProvider.Configuration;

    /// <summary>
    /// Gets a value indicating whether the policy is enabled.
    /// </summary>
    public bool IsEnabled => Configuration.Enabled;

    /// <summary>
    /// Evaluates the rules for a context.
    /// </summary>
    /// <param name="context">The playback context.</param>
    /// <returns>The decision.</returns>
    public PolicyDecision Evaluate(PlaybackContext context) => RuleEvaluator.Evaluate(Configuration, context);

    /// <summary>
    /// Checks whether a stream of <paramref name="kind"/> is allowed, and logs the outcome.
    /// </summary>
    /// <param name="context">The playback context.</param>
    /// <param name="decision">The decision for the context.</param>
    /// <param name="kind">The stream classification.</param>
    /// <param name="stage">Where the check happens (for logs).</param>
    /// <param name="applyConcurrencyLimit">Whether to enforce <see cref="PluginConfiguration.MaxConcurrentVideoTranscodes"/>.</param>
    /// <param name="reason">The denial reason.</param>
    /// <param name="reportAllowed">Whether an allowed decision should be logged/recorded (callers that re-check the same playback repeatedly pass <c>false</c>).</param>
    /// <returns><c>true</c> if allowed.</returns>
    public bool IsAllowed(PlaybackContext context, PolicyDecision decision, TranscodeKind kind, string stage, bool applyConcurrencyLimit, out string reason, bool reportAllowed = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        var configuration = Configuration;
        int limit = applyConcurrencyLimit ? configuration.MaxConcurrentVideoTranscodes : 0;
        int active = limit > 0 ? CountActiveVideoTranscodes(context.DeviceId) : 0;
        bool allowed = RuleEvaluator.IsAllowed(decision, kind, active, limit, out reason);

        if (!allowed)
        {
            _logger.LogInformation(
                "[{Stage}] Blocked {Kind} of '{Item}' for {User} on {Client}/{Device} from {Ip} (local: {IsLocal}): {Reason}. {Explanation}",
                stage,
                kind,
                context.ItemName,
                context.UserName,
                context.Client,
                context.DeviceName,
                context.RemoteIp,
                context.IsLocal,
                reason,
                decision.Explanation);

            // A block found by the session enforcer leads to the session being stopped.
            Record(configuration, context, decision, kind, stage, stage == StageSession ? DecisionOutcome.Stopped : DecisionOutcome.Blocked, reason);
        }
        else if (configuration.LogDecisions && reportAllowed)
        {
            _logger.LogInformation(
                "[{Stage}] Allowed {Kind} of '{Item}' for {User} on {Client}/{Device} from {Ip} (local: {IsLocal}) via {Source}. {Explanation}",
                stage,
                kind,
                context.ItemName,
                context.UserName,
                context.Client,
                context.DeviceName,
                context.RemoteIp,
                context.IsLocal,
                decision.Source,
                decision.Explanation);

            Record(configuration, context, decision, kind, stage, decision.BitrateCapBps is null ? DecisionOutcome.Allowed : DecisionOutcome.Capped, null);
        }

        return allowed;
    }

    // History mirrors the log exactly: it is only ever written right after a log line.
    private void Record(PluginConfiguration configuration, PlaybackContext context, PolicyDecision decision, TranscodeKind kind, string stage, DecisionOutcome outcome, string? reason)
    {
        if (configuration.HistoryEnabled)
        {
            _recorder.Record(context, decision, kind, stage, outcome, reason);
        }
    }

    private int CountActiveVideoTranscodes(string? excludeDeviceId)
        => _sessionManager.Sessions.Count(s =>
            s.TranscodingInfo is { IsVideoDirect: false } info
            && !string.IsNullOrEmpty(info.VideoCodec)
            && !string.Equals(s.DeviceId, excludeDeviceId, StringComparison.Ordinal));
}
