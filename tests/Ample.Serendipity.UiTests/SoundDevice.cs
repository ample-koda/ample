using NAudio.CoreAudioApi;

namespace Ample.Serendipity.UiTests;

/// <summary>Whether this machine can play sound: a test that listens to the Studio is skipped with a reason where it cannot (a hosted runner has no sound device).</summary>
internal static class SoundDevice
{
    /// <summary>Why a test that plays is skipped.</summary>
    public const string Missing = "no sound device on this machine";

    /// <summary>Gets whether there is an output to play on.</summary>
    public static bool IsThere { get; } = Look();

    private static bool Look()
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
