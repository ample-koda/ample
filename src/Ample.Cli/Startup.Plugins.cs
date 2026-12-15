namespace Ample.Cli;

/// <summary>Instrument plugins (the Standard) on the command line and the server, only when AMPLE_PLUGINS=1 (never on a public Remix server).</summary>
internal static partial class Startup
{
    static partial void Extended(string[] args) => Ample.Plugins.Standard.StandardHost.InstallWhenAsked(args);
}
