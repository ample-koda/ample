using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The headphone output of Perform (PF15): a second WASAPI device that plays a <see cref="CueBus"/>. The device is the one the person chose in the settings
/// (<c>Playback.CueDeviceId</c>, a setting of this machine, never of a project). It is never the default device of Windows and never the device the master
/// plays on, so the cue cannot reach the audience: such a choice is refused with a reason instead.
/// </summary>
public sealed class CueOutput : IDisposable, ISoundDevice
{
    private readonly object gate = new();
    private readonly CueBus bus;
    private WasapiOut? output;
    private MMDevice? device;

    /// <summary>Initializes a new instance of the <see cref="CueOutput"/> class.</summary>
    /// <param name="bus">The cue the master writes.</param>
    public CueOutput(CueBus bus)
    {
        this.bus = bus ?? throw new ArgumentNullException(nameof(bus));
        StudioActivity.Shared.Add(this);
    }

    /// <inheritdoc/>
    bool ISoundDevice.Sounding => IsOpen;

    /// <summary>Gets whether the headphones play.</summary>
    public bool IsOpen { get { lock (gate) return output is not null; } }

    /// <summary>Gets the name of the headphone device while it plays (empty while closed).</summary>
    public string DeviceName { get; private set; } = string.Empty;

    /// <summary>
    /// Says why a chosen device cannot be the headphones (null when it can): none chosen, the master's own device, or a device that is not there now.
    /// One rule for the settings page and for <see cref="Open"/>.
    /// </summary>
    /// <param name="cueDeviceId">The id from the settings.</param>
    /// <param name="masterDeviceId">The id of the device the master plays on now (empty when it is closed or unknown).</param>
    /// <param name="available">The devices that exist now.</param>
    /// <returns>The reason, or null.</returns>
    public static string? WhyNot(string? cueDeviceId, string? masterDeviceId, IReadOnlyList<(string Id, string Name)> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        if (string.IsNullOrEmpty(cueDeviceId)) return "No headphone device is chosen (Settings, Audio and playback, Headphone cue device).";
        if (!available.Any(d => string.Equals(d.Id, cueDeviceId, StringComparison.Ordinal))) return "The headphone device is not connected.";
        if (string.Equals(cueDeviceId, masterDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return "The headphone device is the one the master plays on: the audience would hear the cue. Choose another device.";
        }

        return null;
    }

    /// <summary>Opens the headphones on a device (the UI thread); nothing happens when they already play.</summary>
    /// <param name="cueDeviceId">The id from the settings.</param>
    /// <param name="masterDeviceId">The master's device as the settings name it (empty: the default device of Windows); resolved here to the real device.</param>
    /// <param name="latencyMs">The latency asked of the device.</param>
    /// <returns>Null when the headphones play, else the reason they do not.</returns>
    public string? Open(string? cueDeviceId, string? masterDeviceId, int latencyMs = StudioAudioOutput.DefaultLatencyMs)
    {
        lock (gate)
        {
            if (output is not null) return null;
            try
            {
                if (WhyNot(cueDeviceId, MasterId(masterDeviceId), AudioDevices.List()) is { } why) return why;
                using MMDeviceEnumerator enumerator = new();
                device = enumerator.GetDevice(cueDeviceId);
                if (device.State != DeviceState.Active) throw new InvalidOperationException("The headphone device is not active.");
                WaveFormat format;
                using (AudioClient probe = device.AudioClient) format = probe.MixFormat;
                int rate = format.SampleRate > 0 ? format.SampleRate : 48000, channels = Math.Clamp(format.Channels, 1, 8);
                output = new WasapiOut(device, AudioClientShareMode.Shared, true, Math.Clamp(latencyMs, 10, 500));
                output.Init(new CueProvider(bus, rate, channels));
                DeviceName = device.FriendlyName;
                bus.Listening = true;
                output.Play();
                return null;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NAudio.MmException)
            {
                Close();
                return "The headphone device could not be opened.";
            }
        }
    }

    /// <summary>Stops the headphones; the master side stops writing the cue.</summary>
    public void Close()
    {
        lock (gate)
        {
            bus.Listening = false;
            try
            {
                output?.Stop();
                output?.Dispose();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NAudio.MmException)
            {
                // a device that went away: nothing left to close
            }

            output = null;
            device?.Dispose();
            device = null;
            DeviceName = string.Empty;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Close();

    /// <summary>The id of the device the master really plays on: the shared output's open device, else what the settings resolve to now.</summary>
    private static string MasterId(string? setting)
    {
        string open = StudioAudioOutput.Shared.OpenDeviceId;
        if (open.Length > 0) return open;
        using MMDevice master = AudioDevices.Open(setting);
        return master.ID;
    }

    /// <summary>Hands the cue to WASAPI as 32-bit float samples.</summary>
    private sealed class CueProvider(CueBus bus, int rate, int channels) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);

        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = count / (4 * channels);
            Span<float> samples = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * 4 * channels));
            bus.Read(samples, frames, channels, rate);
            return frames * 4 * channels;
        }
    }
}
