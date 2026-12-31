using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Ample.Audio.Streaming;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The one owner of the output device for the new playback of the Studio (plan/native-studio-fuse.md 3.1): file previews, port previews, listening and Fuse. One
/// WASAPI output (shared mode, the latency of the settings) runs an <see cref="AudioMix"/> at the device's own rate and channels; voices are added and taken out
/// from the UI thread. The device opens with the first voice and closes when the last one leaves. A device that cannot be opened makes <see cref="Add"/> return
/// false; the caller says so instead of failing.
/// </summary>
public sealed partial class StudioAudioOutput : IDisposable, ISoundDevice
{
    /// <summary>The latency of the output when the settings say nothing (the safe value of the live-mode decision, 2026-11-25).</summary>
    public const int DefaultLatencyMs = 40;

    private static readonly Lazy<StudioAudioOutput> SharedInstance = new(Create);

    // perf review (the audio thread and the UI never wait for each other): the gate guards opening, closing and the voice list; what is read every
    // frame (the clock, the peak, the format, the device) is published in volatile fields and read without it
    private readonly object gate = new();
    private IWavePlayer? output;
    private MMDevice? device;
    private volatile AudioMix? mix;
    private volatile AudioMix? clockMix;   // the mix whose clock is the audio clock: the open one (none while closed: the clock stands at the carry)
    private MixProvider? provider;   // what the open device reads
    private MixProvider? retired;   // what the last closed device read: the next open waits until its thread is out of it
    private volatile string openId = string.Empty;
    private volatile float volume = 1f;
    private bool disposed;

    private StudioAudioOutput() => StudioActivity.Shared.Add(this);

    /// <inheritdoc/>
    bool ISoundDevice.Sounding => mix is { Resting: false };   // it closes with its last voice; the live keys keep it open while they wait

    /// <summary>Gets the one output of the application (made on first use, closed when the application exits).</summary>
    public static StudioAudioOutput Shared => SharedInstance.Value;

    /// <summary>Gets or sets the id of the device (empty: the default device); used when the output opens next.</summary>
    public string DeviceId
    {
        get => deviceId;
        set
        {
            if (string.Equals(deviceId, value, StringComparison.Ordinal)) return;
            deviceId = value;
            DeviceChosen();   // the live sounds keep the output open, so they move to the new device themselves
        }
    }

    private volatile string deviceId = AudioDevices.Default;

    /// <summary>Gets or sets the latency asked of the device in milliseconds (10 to 500); used when the output opens next.</summary>
    public int LatencyMs { get; set; } = DefaultLatencyMs;

    /// <summary>Gets the rate of the mix (0 while closed).</summary>
    public int SampleRate => mix?.SampleRate ?? 0;

    /// <summary>Gets the channels of the mix (0 while closed).</summary>
    public int Channels => mix?.Channels ?? 0;

    /// <summary>Gets the latency of the output: as asked of the device, or what waits in it while live playing has its small buffers.</summary>
    public TimeSpan OutputLatency => TimeSpan.FromMilliseconds(Load.QueueMs is > 0 and var queue ? queue : Math.Clamp(LatencyMs, 10, 500));

    /// <summary>
    /// Gets the audio clock: the frames mixed, carried over a close and the next open (a deck that worked out its start frame while another voice held the
    /// output, which then closed, used to wait as long as that output had played: deck A of the DJ check stayed silent in 3 of 13 runs).
    /// </summary>
    public long FramesPlayed => clockMix is { } clock ? clock.FramesMixed : Interlocked.Read(ref clockCarry);

    private long clockCarry;   // the clock of the last mix, the start of the next one

    /// <summary>Gets the headphone cue of Perform (PF15): the master writes the cued decks and itself into it, a <see cref="CueOutput"/> reads it.</summary>
    public CueBus Cue { get; } = new();

    /// <summary>Gets the id of the device the output plays on now (empty while closed): the headphones must be another device.</summary>
    public string OpenDeviceId => openId;

    /// <summary>Gets how busy the audio thread is and the dropouts since the output opened (reset at each open; <see cref="AudioLoad.Reset"/> at a play).</summary>
    public AudioLoad Load { get; } = new();

    /// <summary>Gets the peak of the last buffer of the whole mix.</summary>
    public float Peak => mix?.Peak ?? 0f;

    /// <summary>Gets the peak of the left channel of the last buffer, before the listening volume (as the song player's meter shows it).</summary>
    public float PeakLeft => mix?.PeakLeft ?? 0f;

    /// <summary>Gets the peak of the right channel of the last buffer, before the listening volume (the left one for a mono output).</summary>
    public float PeakRight => mix?.PeakRight ?? 0f;

    /// <summary>Gets or sets the listening volume of everything on this output (0 to <see cref="ListeningVolume.Most"/>).</summary>
    public float Volume
    {
        get => volume;
        set
        {
            volume = ListeningVolume.Held(value);
            if (mix is { } m) m.Volume = volume;   // an output that opens meanwhile takes it again when it is published
        }
    }

    /// <summary>Gets how many voices the mix holds (0 while the output is closed); for tests.</summary>
    internal int Voices => mix?.Count ?? 0;

    /// <summary>Raised (on the thread that added it, outside the gate) when a voice was added: the hover of a value stops its audition when the song starts.</summary>
    public event Action<IAudioVoice>? VoiceAdded;

    /// <summary>Opens the output when it is closed and adds a voice.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>False when no device could be opened.</returns>
    public bool Add(IAudioVoice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (gate)
        {
            if (disposed) return false;
            if (mix is null && !Open()) return false;
            mix!.Add(voice);
            Interlocked.Exchange(ref failedFrames, 0);   // a Play after a fault gets its own second
            try
            {
                if (output?.PlaybackState != PlaybackState.Playing) output?.Play();
                started = true;
                // a song that starts now is not the one a failed reopen ended
                if (voice is not (MidiLive.LiveVoice or MetronomeVoice)) ForgetGivenUp();
            }
            catch
            {
                mix.Remove(voice);   // the device did not start: the voice was never heard and is not kept
                throw;
            }
        }

        try
        {
            VoiceAdded?.Invoke(voice);
        }
        catch
        {
            Remove(voice);   // one rule for every caller: a voice whose adding failed is not in the mix (its owner closes it; it must not be read after that)
            throw;
        }

        return true;
    }

    /// <summary>Opens the output off the calling thread when it is closed (opening a device takes long), then adds the voice.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>False when no device could be opened.</returns>
    public async Task<bool> AddAsync(IAudioVoice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        if (mix is null)
        {
            bool open = await Task.Run(() =>
            {
                lock (gate) return !disposed && (mix is not null || Open());
            }).ConfigureAwait(true);
            if (!open) return false;
        }

        return Add(voice);   // the output is open: a moment under the gate (it opens again here only when it closed meanwhile)
    }

    /// <summary>Puts one voice in the place of another in one step (<see cref="AudioMix.Replace"/>); nothing opens.</summary>
    /// <param name="old">The voice that leaves.</param>
    /// <param name="voice">The voice that comes in.</param>
    /// <returns>False when the output is closed or the old voice is not in it.</returns>
    public bool Replace(IAudioVoice old, IAudioVoice voice)
    {
        lock (gate)
        {
            if (mix is null || !mix.Replace(old, voice)) return false;
        }

        VoiceAdded?.Invoke(voice);
        return true;
    }

    /// <summary>Takes a voice out; the output closes when no voice is left (the device is let go off the calling thread).</summary>
    /// <param name="voice">The voice.</param>
    public void Remove(IAudioVoice voice)
    {
        bool lost = false;
        lock (gate)
        {
            if (mix is null) return;
            mix.Remove(voice);
            if (mix.Count == 0) Close(wait: false);
            else if (!live || SwitchWhenOnlyLive()) return;   // the song stopped: the live sounds that stay get their small buffers
            else lost = true;
        }

        if (lost) LiveLost?.Invoke();
    }

    /// <summary>Gets the format a voice must render: the rate and the channels the output would open with now, opening nothing.</summary>
    /// <returns>The rate and the channels; 48000 and 2 when no device answers.</returns>
    public (int Rate, int Channels) ProbeFormat()
    {
        lock (gate)
        {
            if (mix is { } m) return (m.SampleRate, m.Channels);
        }

        try
        {
            using MMDevice probe = AudioDevices.Open(DeviceId);
            WaveFormat f = probe.AudioClient.MixFormat;
            return (f.SampleRate > 0 ? f.SampleRate : 48000, Math.Clamp(f.Channels, 1, 8));
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidOperationException or ArgumentException)
        {
            return (48000, 2);
        }
    }

    /// <summary>Closes the output (every voice is dropped).</summary>
    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Close(wait: true);
        }
    }

    private readonly float[] scope = new float[1024];
    private int scopeAt;

    /// <summary>Copies the last samples of the mix (first channel, oldest first) for a display; a torn read only shows in the picture.</summary>
    /// <param name="into">1024 values.</param>
    public void Recent(float[] into)
    {
        ArgumentNullException.ThrowIfNull(into);
        int at = Volatile.Read(ref scopeAt);
        for (int i = 0; i < into.Length; i++) into[i] = scope[(at + i) & (scope.Length - 1)];
    }

    private void Keep(ReadOnlySpan<float> samples, int channels)
    {
        int at = scopeAt;
        for (int i = 0; i < samples.Length; i += channels, at = (at + 1) & (scope.Length - 1)) scope[at] = samples[i];
        Volatile.Write(ref scopeAt, at);
    }

    // Hooks on every mixed buffer for parts that are not in every build (filled in by a partial file; without it the calls are left out).
    partial void BeforeDevice(Span<float> samples, bool lost);

    // the scripted demos and the Pulse meter tests: the recording gets the mix, the device gets silence (nothing sounds in the person's earphones)
    internal bool SilentDevice { get; set; }

    // the first use can come from any thread, and the application takes a handler only on its own: an error here would be kept as the answer of Shared for good
    internal static StudioAudioOutput Create()
    {
        StudioAudioOutput shared = new();
        if (Application.Current is not { } app) return shared;
        void Hook() => app.Exit += (_, _) => shared.Dispose();
        if (app.Dispatcher.CheckAccess()) Hook();
        else app.Dispatcher.BeginInvoke(Hook);
        return shared;
    }

    private bool Open()
    {
        for (int tries = 1; ; tries++)
        {
            try
            {
                return OpenOnce();
            }
            catch (InvalidComObjectException)
            {
                // seen under Wine: LowLatencyOutput let go of the object of the device that this class held. It has its own now; this stays for a device that goes
                Close(wait: true);
                if (tries == MostTries) return false;
            }
        }
    }

    private const int MostTries = 3;

    /// <summary>Gets whether the song is silent because of a fault: it threw, or the mix has thrown for a second on end.</summary>
    public bool SongSilent => mix is { } now && (now.SongFailed || Interlocked.Read(ref failedFrames) >= now.SampleRate);

    /// <summary>Gets the fault for which the song is silent (<see cref="SongSilent"/>), or null.</summary>
    public Exception? SongFault => !SongSilent ? null : mix?.SongFault ?? Volatile.Read(ref mixFault);

    private long failedFrames;   // in a row
    private Exception? mixFault;

    /// <summary>Runs in every buffer: before the mix (false), and before what takes the mixed sound (true). A test.</summary>
    internal Action<bool>? Filling { get; set; }

    /// <summary>Runs at each try to open the device (a test).</summary>
    internal Action? Opening { get; set; }

    private bool OpenOnce()
    {
        try
        {
            Opening?.Invoke();
            device = AudioDevices.Open(DeviceId);
            WaveFormat format;
            using (AudioClient probe = device.AudioClient) format = probe.MixFormat;
            long start = FramesPlayed;   // the clock stood still at the close: the next play was placed on it
            AudioMix made = new(format.SampleRate > 0 ? format.SampleRate : 48000, Math.Clamp(format.Channels, 1, 8), start) { Volume = volume };
            retired?.WaitIdle();   // the cue ring has one writer: the old device thread is out of its last buffer
            Cue.Reset(made.SampleRate);
            StartPlayer(device, made);
            openId = device.ID;
            openWanted = DeviceId;
            clockMix = made;
            mix = made;
            made.Volume = volume;   // a volume set while it opened
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NAudio.MmException)
        {
            Close(wait: true);
            return false;
        }
    }

    // under the gate. The step of the governor decides how the device opens; plain playback has the normal output
    private IWavePlayer MakePlayer(MMDevice from, bool forLive)
    {
        LatencyStep step = forLive ? governor.Current : new LatencyStep(OutputShare.Safe, 0);
        return step.Share == OutputShare.Safe
            ? new WasapiOut(from, AudioClientShareMode.Shared, true, Math.Clamp(LatencyMs, 10, 500))
            : new LowLatencyOutput(from.ID, step);
    }

    // under the gate: the output is taken out at once; stopping the device and letting it go (tens to hundreds of ms) runs off the calling thread unless
    // it must be done now (the application ends, an open failed)
    private void Close(bool wait)
    {
        (IWavePlayer? oldOutput, MMDevice? oldDevice, AudioMix? closing) = (output, device, mix);
        Load.QueueMs = 0;
        output = null;
        started = false;
        device = null;
        mix = null;
        openId = string.Empty;
        if (provider is { } old)
        {
            old.Retire();   // the device's thread runs until it stopped: from now on it renders silence and writes nothing the next master owns
            old.WaitIdle();   // a buffer it started before the retire ends first (a few ms), so the clock below counts it
            retired = old;
            provider = null;
        }

        if (closing is not null)
        {
            // review of #2084: the clock stands still at the stop, so a play placed on it now starts where the next mix starts (the old thread no longer counts)
            Interlocked.Exchange(ref clockCarry, closing.FramesMixed);
            clockMix = null;
        }

        if (oldOutput is null && oldDevice is null && closing is null) return;
        if (wait) LetGo(oldOutput, oldDevice);
        else _ = Task.Run(() => LetGo(oldOutput, oldDevice));
    }

    private void LetGo(IWavePlayer? oldOutput, MMDevice? oldDevice)
    {
        try
        {
            BeforeLetGo?.Invoke();
            oldOutput?.Stop();
            oldOutput?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NAudio.MmException)
        {
            // a device that went away: nothing left to close
        }

        try
        {
            oldDevice?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // gone already
        }
    }

    /// <summary>Runs a step while the gate of the output is held (for the tests: the per-frame reads must not wait for it).</summary>
    /// <param name="step">The step.</param>
    internal void WhileGateHeld(Action step)
    {
        lock (gate) step();
    }

    /// <summary>Makes an output of its own, not the shared one (for the tests).</summary>
    /// <returns>The output.</returns>
    internal static StudioAudioOutput ForTests() => new();

    /// <summary>Makes a mix the open one without a device and gives its provider (for the tests: the provider stands for the device's audio thread).</summary>
    /// <param name="made">The mix.</param>
    /// <param name="player">What stands for the player of the device, or null.</param>
    /// <returns>What the device's audio thread reads.</returns>
    internal IWaveProvider AttachForTests(AudioMix made, IWavePlayer? player = null)
    {
        lock (gate)
        {
            output = player;
            mix = made;
            clockMix = made;
            openWanted = DeviceId;
            return TakeProvider(made);
        }
    }

    /// <summary>Closes the output as a stop does (the device is let go off the calling thread; for the tests).</summary>
    internal void CloseForTests()
    {
        lock (gate) Close(wait: false);
    }

    /// <summary>Gets or sets a step run before a closing device is stopped (for the tests: a device that is slow to stop).</summary>
    internal Action? BeforeLetGo { get; set; }

    private MixProvider TakeProvider(AudioMix made) => provider = new MixProvider(made, this);

    /// <summary>Hands the mix to WASAPI as 32-bit float samples.</summary>
    private sealed class MixProvider(AudioMix mix, StudioAudioOutput owner) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);

        private int reading;
        private volatile bool retired;
        private AudioThreadClass? audioClass;

        // the thread that reads this is NAudio's, at the normal priority: it is raised at its first buffer (not for a test's thread)
        public void RaiseThread() => audioClass = new AudioThreadClass();

        public AudioThreadState ThreadState => audioClass?.State ?? AudioThreadState.None;

        // the output closed: the device's thread renders silence until it stopped (the clock, the scope, the recording and the cue belong to the next master)
        public void Retire()
        {
            retired = true;
            Interlocked.MemoryBarrier();
        }

        // after Retire: waits until the device's thread is out of a buffer it started before the close (a buffer: a few ms), then gives back what the thread
        // took: here and not at "the next buffer", because NAudio's thread often ends without one, and the handle of Windows stayed ours
        public void WaitIdle()
        {
            SpinWait spin = default;
            while (Volatile.Read(ref reading) != 0) spin.SpinOnce();
            audioClass?.Exit();
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref reading);
            Interlocked.Increment(ref owner.asked);
            try
            {
                return Fill(buffer, offset, count);
            }
            finally
            {
                Interlocked.Decrement(ref reading);
            }
        }

        private int Fill(byte[] buffer, int offset, int count)
        {
            int frames = count / (4 * mix.Channels);
            Span<float> samples = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * 4 * mix.Channels));
            if (retired)
            {
                samples.Clear();
                return frames * 4 * mix.Channels;
            }

            audioClass?.Enter();
            long started = Stopwatch.GetTimestamp();
            // Nothing thrown here may reach the output. NAudio's ends its thread, goes on saying that it plays and starts no more; our own opens the
            // device again, where the same fault waits. The next buffer is tried again
#pragma warning disable CA1031
            bool lost = false;
            try
            {
                owner.Filling?.Invoke(false);
                mix.Render(samples, frames);
                Interlocked.Exchange(ref owner.failedFrames, 0);
            }
            catch (Exception ex)
            {
                samples.Clear();
                lost = true;
                Volatile.Write(ref owner.mixFault, ex);
                Interlocked.Add(ref owner.failedFrames, frames);
                mix.Faults.Tell(AudioMix.PartLost, ex, elsewhere: true);
            }

            try
            {
                owner.BeforeDevice(samples, lost);   // first, and also with silence: a recording keeps its time
                owner.Filling?.Invoke(true);
                owner.Keep(samples, mix.Channels);   // R3: the equalizer behind Koda
                owner.Cue.Commit(samples, frames, mix.Channels);   // PF15: the headphones get the cued decks and the master (nothing while none listens)
            }
            catch (Exception ex)
            {
                mix.Faults.Tell("The recording, the headphones or the meters miss a part of the sound", ex, elsewhere: true);
            }
#pragma warning restore CA1031

            if (owner.SilentDevice) samples.Clear();
            owner.Load.Record(started, Stopwatch.GetTimestamp(), frames, mix.SampleRate);   // the share of the buffer's time the fill took
            return frames * 4 * mix.Channels;
        }
    }
}
