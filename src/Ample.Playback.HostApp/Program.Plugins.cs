namespace Ample.Playback.HostApp;

/// <summary>The plugins of this computer in the player's host, only when the person asked for them (AMPLE_PLUGINS=1), as in the CLI. Without them a tracker plays with those slots silent.</summary>
internal static partial class Program
{
    static partial void InstallPlugins(string[] args) => Ample.Plugins.Standard.StandardHost.InstallWhenAsked(args);
}
