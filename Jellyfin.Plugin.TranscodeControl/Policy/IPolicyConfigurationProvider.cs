using Jellyfin.Plugin.TranscodeControl.Configuration;

namespace Jellyfin.Plugin.TranscodeControl.Policy;

/// <summary>
/// Supplies the current configuration. Abstracted so services do not depend on the static plugin instance.
/// </summary>
public interface IPolicyConfigurationProvider
{
    /// <summary>
    /// Gets the current configuration.
    /// </summary>
    PluginConfiguration Configuration { get; }
}

/// <summary>
/// Reads the configuration from the loaded plugin instance.
/// </summary>
internal sealed class PluginPolicyConfigurationProvider : IPolicyConfigurationProvider
{
    private static readonly PluginConfiguration _disabled = new() { Enabled = false };

    /// <inheritdoc />
    public PluginConfiguration Configuration => Plugin.Instance?.Configuration ?? _disabled;
}
