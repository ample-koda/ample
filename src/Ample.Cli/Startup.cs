namespace Ample.Cli;

/// <summary>What runs before a command: a build may add its own setup in another part of this class.</summary>
internal static partial class Startup
{
    /// <summary>Runs the setup of this build with the arguments of the program.</summary>
    /// <param name="args">The arguments.</param>
    public static void Before(string[] args) => Extended(args);

    static partial void Extended(string[] args);
}
