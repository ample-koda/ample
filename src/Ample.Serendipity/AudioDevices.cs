using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Ample.Serendipity;

/// <summary>
/// The audio output devices the person can choose from. A saved choice is only an id: the device may be unplugged next time, so every use resolves
/// it against the devices that exist now and falls back to the default device (an empty id) instead of failing.
/// </summary>
public static class AudioDevices
{
    /// <summary>The id that means "the default device of Windows".</summary>
    public const string Default = "";

    /// <summary>Gets the active output devices (id and name), without the default entry.</summary>
    /// <returns>The devices; empty when none can be listed.</returns>
    public static IReadOnlyList<(string Id, string Name)> List()
    {
        try
        {
            using MMDeviceEnumerator enumerator = new();
            return [.. enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => (d.ID, d.FriendlyName))];
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return [];   // no audio service: the list is empty and the default (nothing) is all there is
        }
    }

    /// <summary>Gets the id to use: the wanted one when that device exists now, else the default.</summary>
    /// <param name="wanted">The saved id, or null or empty for the default.</param>
    /// <param name="available">The devices that exist now.</param>
    /// <returns>An id from <paramref name="available"/>, or <see cref="Default"/>.</returns>
    public static string Resolve(string? wanted, IReadOnlyList<(string Id, string Name)> available) =>
        !string.IsNullOrEmpty(wanted) && available.Any(d => string.Equals(d.Id, wanted, StringComparison.Ordinal)) ? wanted : Default;

    /// <summary>Opens the device to play on: the chosen one when it exists and can be opened, else the default device of Windows.</summary>
    /// <param name="wanted">The saved id, or null or empty for the default.</param>
    /// <returns>The device; the caller disposes it.</returns>
    public static MMDevice Open(string? wanted)
    {
        using MMDeviceEnumerator enumerator = new();
        if (!string.IsNullOrEmpty(wanted))
        {
            try
            {
                MMDevice chosen = enumerator.GetDevice(wanted);
                if (chosen.State == DeviceState.Active) return chosen;
                chosen.Dispose();
            }
            catch (Exception ex) when (ex is COMException or ArgumentException)
            {
                // the device is gone: the default device is used
            }
        }

        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }
}
