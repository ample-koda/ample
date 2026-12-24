namespace Ample.Server.Tests;

/// <summary>A test that needs ffmpeg (AMPLE_FFMPEG or ffmpeg on the path): Skipped with the reason where it cannot start.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class FfmpegFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Here = new(() =>
    {
        try
        {
            string program = Environment.GetEnvironmentVariable("AMPLE_FFMPEG") ?? "ffmpeg";
            System.Diagnostics.ProcessStartInfo info = new(program) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("-version");
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(info)!;
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    });

    public override string? Skip { get => base.Skip ?? (Here.Value ? null : "ffmpeg is not on this machine (set AMPLE_FFMPEG or put it on the path)"); set => base.Skip = value; }
}
