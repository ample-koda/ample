using System.IO;
using NAudio.CoreAudioApi;

namespace Ample.Serendipity.Tests;

/// <summary>A test that needs a file of the sources that is not in every copy of them: skipped where the file is missing.</summary>
public sealed class RepoFileFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="RepoFileFactAttribute"/> class.</summary>
    /// <param name="relativePath">The path of the file, from the root of the sources, with forward slashes.</param>
    public RepoFileFactAttribute(string relativePath)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        if (dir is null || !File.Exists(Path.Combine(dir, relativePath))) Skip = relativePath + " is not in this copy of the sources";
    }
}

/// <summary>A test that plays through the real output: skipped on a machine without a sound device.</summary>
public sealed class AudioDeviceFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="AudioDeviceFactAttribute"/> class.</summary>
    public AudioDeviceFactAttribute()
    {
        if (!HasOutput()) Skip = "no sound device on this machine";
    }

    private static bool HasOutput()
    {
        try
        {
            using MMDeviceEnumerator enumerator = new();
            return enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return false;
        }
    }
}
