using System.IO;
using Jellyfin.Plugin.TranscodeControl.Api;
using Jellyfin.Plugin.TranscodeControl.History;
using Jellyfin.Plugin.TranscodeControl.Policy;
using Jellyfin.Plugin.TranscodeControl.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.TranscodeControl;

/// <summary>
/// Registers the plugin's services with the Jellyfin DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<IPolicyConfigurationProvider, PluginPolicyConfigurationProvider>();
        serviceCollection.AddSingleton<PlaybackContextFactory>();
        serviceCollection.AddSingleton<TranscodePolicyService>();
        serviceCollection.AddScoped<PlaybackInfoPolicyFilter>();

        // Decision history lives in Jellyfin's data folder (not the versioned plugin folder) so it survives upgrades.
        serviceCollection.AddSingleton(sp => new HistoryStore(
            Path.Combine(sp.GetRequiredService<IApplicationPaths>().DataPath, "transcodecontrol", "history.db")));
        serviceCollection.AddSingleton<HistoryRecorder>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<HistoryRecorder>());

        // Hook the PlaybackInfo / LiveStreams endpoints. ServiceFilter resolves the filter from DI per request.
        serviceCollection.PostConfigure<MvcOptions>(options => options.Filters.AddService<PlaybackInfoPolicyFilter>());

        // Safety net for clients that start a transcode without going through PlaybackInfo.
        serviceCollection.AddHostedService<ActiveSessionEnforcer>();
    }
}
