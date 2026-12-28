using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>A test that needs a file of the sources that is not in every copy of them: skipped where the file is missing.</summary>
public sealed class RepoFileFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="RepoFileFactAttribute"/> class.</summary>
    /// <param name="relativePath">The path of the file, from the root of the sources, with forward slashes.</param>
    public RepoFileFactAttribute(string relativePath)
    {
        string? dir = global::Ample.Testing.RepoRoot.FolderOrNull;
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

    /// <summary>Asks for a device to play on.</summary>
    /// <returns>True when there is one.</returns>
    internal static bool HasOutput()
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

/// <summary>The same for a test with rows.</summary>
public sealed class AudioDeviceTheoryAttribute : TheoryAttribute
{
    /// <summary>Initializes a new instance of the <see cref="AudioDeviceTheoryAttribute"/> class.</summary>
    public AudioDeviceTheoryAttribute()
    {
        if (!AudioDeviceFactAttribute.HasOutput()) Skip = "no sound device on this machine";
    }
}

/// <summary>A test that takes the sound device for itself: skipped without a device with exclusive mode, and while something sounds on it (the test would silence it).</summary>
public sealed class ExclusiveDeviceFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="ExclusiveDeviceFactAttribute"/> class.</summary>
    public ExclusiveDeviceFactAttribute()
    {
        try
        {
            using MMDeviceEnumerator enumerator = new();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                Skip = "no sound device on this machine";
                return;
            }

            using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using AudioClient client = device.AudioClient;
            WaveFormat mix = client.MixFormat;
            if (device.AudioMeterInformation.MasterPeakValue > 0) Skip = "something sounds on the device";
            else if (!client.IsFormatSupported(AudioClientShareMode.Exclusive, new WaveFormat(mix.SampleRate, 16, mix.Channels))) Skip = "the sound device has no exclusive mode";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Skip = "the sound device does not answer";
        }
    }
}
