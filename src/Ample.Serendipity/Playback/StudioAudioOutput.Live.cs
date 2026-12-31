using System.Runtime.InteropServices;
using Ample.Audio.Streaming;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The output while live playing is active (plan M25, LK4): small buffers, and a step back to bigger ones when buffers are missed (<see cref="LatencyGovernor"/>).
/// Plain playback keeps its own latency. The device is opened again only at a moment nothing but the live sounds plays; a step back is taken at once, also under a
/// playing song: a short gap instead of crackling that goes on. The mix and its clock stay the same, so the song goes on where it was.
/// </summary>
public sealed partial class StudioAudioOutput
{
    private static readonly TimeSpan WatchEvery = TimeSpan.FromMilliseconds(250);

    private readonly LatencyGovernor governor = new(TimeProvider.System);
    private Timer? watch;
    private bool live;   // under the gate: live playing is active
    private string liveLatency = LiveLatencyChoices.Small;
    private int liveBufferMs;
    private volatile string openWanted = string.Empty;   // the choice of the person the open device was opened for
    private DateTimeOffset liveSince;   // under the gate: when live playing started
    private int missedBefore;   // under the gate: the buffers missed in this session by the outputs before the open one
    private LatencyStep openStep;   // under the gate: how the device was opened
    private int watching;
    private int openings;   // under the gate: goes up each time a device is opened

    /// <summary>
    /// Gets or sets whether the thread of the normal output is raised (<see cref="AudioThreadRaise"/>) from the next time the device opens. Off: the normal
    /// priority, to compare; a Studio started with AMPLE_AUDIO_THREAD=normal starts with it off. "Small buffers" and "Exclusive" have a thread of their own
    /// (<see cref="LowLatencyOutput"/>), which is always raised: this does not switch that off.
    /// </summary>
    public static bool RaiseSongThread { get; set; } = Environment.GetEnvironmentVariable("AMPLE_AUDIO_THREAD") != "normal";

    /// <summary>Gets what was done for the thread that fills the open device (<see cref="AudioThreadState.None"/>: closed, or not played yet).</summary>
    public AudioThreadState AudioThread
    {
        get
        {
            lock (gate) return output is LowLatencyOutput low ? low.ThreadState : provider?.ThreadState ?? AudioThreadState.None;
        }
    }

    /// <summary>Raised (on any thread, outside the gate) when the device went away under the live sounds, or another device or rate is needed: they must be made again.</summary>
    public event Action? LiveLost;

    /// <summary>Raised (on any thread, outside the gate) when the output took a step back because buffers were missed.</summary>
    public event Action<OutputLatencyReport>? LatencyStepped;

    /// <summary>Gets or sets what live playing asks of the buffers (<see cref="LiveLatencyChoices"/>); a change while it is active starts again at the top.</summary>
    public string LiveLatency
    {
        get => liveLatency;
        set => UseLiveBuffers(value, liveBufferMs);
    }

    /// <summary>Gets the smallest buffer live playing asks for, in milliseconds; 0 for the smallest the device takes.</summary>
    public int LiveBufferMs => liveBufferMs;

    /// <summary>Sets what live playing asks of the buffers; a change while it is active starts again at the top.</summary>
    /// <param name="mode">One of <see cref="LiveLatencyChoices"/>.</param>
    /// <param name="smallestMs">One of <see cref="LiveLatencyChoices.Sizes"/>.</param>
    public void UseLiveBuffers(string? mode, int smallestMs)
    {
        (string known, int size) = (LiveLatencyChoices.Known(mode), LiveLatencyChoices.KnownSize(smallestMs));
        lock (gate)
        {
            if (known == liveLatency && size == liveBufferMs) return;
            (liveLatency, liveBufferMs) = (known, size);
        }

        BackToSmallBuffers();
    }

    /// <summary>Goes back to the buffers of the settings after steps back; under a playing song that happens when the song stops.</summary>
    public void BackToSmallBuffers()
    {
        bool lost;
        lock (gate)
        {
            if (!live) return;
            governor.Start(liveLatency, liveBufferMs);
            lost = mix is not null && !SwitchWhenOnlyLive();
        }

        if (lost) LiveLost?.Invoke();
    }

    /// <summary>Gets a value indicating whether the output is open.</summary>
    public bool IsOpen => mix is not null;

    /// <summary>Gets a value indicating whether something else than live sounds plays.</summary>
    public bool PlaysOther => mix is { } m && !m.OnlyLive;

    /// <summary>Gets a value indicating whether what plays keeps other buffers than live playing asks for: they come when it stops.</summary>
    public bool BuffersWait
    {
        get
        {
            lock (gate) return BuffersWaitUnderGate;
        }
    }

    private bool BuffersWaitUnderGate => live && PlaysOther && openStep != governor.Current;

    /// <summary>
    /// Gets the open output, or null while it is closed. It waits for a device that opens or closes: not for each frame of a window, and never on the thread of
    /// the device.
    /// </summary>
    public OpenOutput? Now
    {
        get
        {
            lock (gate)
            {
                return mix is { } m
                    ? new OpenOutput(openings, openId, m.SampleRate, live, DeviceWaits, BuffersWaitUnderGate, Report()) { Thread = AudioThread }
                    : null;
            }
        }
    }

    /// <summary>Gets a value indicating whether another device was chosen than the open one: what plays goes on where it started, and the new one is used after it.</summary>
    public bool DeviceWaits => mix is not null && !string.Equals(openWanted, deviceId, StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether live playing is active.</summary>
    public bool IsLive => Volatile.Read(ref live);

    /// <summary>Gets the latency of the output as it is now.</summary>
    public OutputLatencyReport Latency
    {
        get
        {
            lock (gate) return Report();
        }
    }

    /// <summary>Live playing starts: the output opens (or, when only live sounds are on it, opens again) with small buffers.</summary>
    /// <returns>The rate and the channels a live sound must have, or null when no device could be opened.</returns>
    public (int Rate, int Channels)? BeginLive()
    {
        bool lost = false;
        try
        {
            lock (gate)
            {
                if (disposed) return null;
                if (!live)
                {
                    live = true;
                    (liveSince, missedBefore) = (DateTimeOffset.UtcNow, 0);
                    governor.Start(liveLatency, liveBufferMs);
                    watch ??= new Timer(_ => Watch(), null, WatchEvery, WatchEvery);
                    if (mix is not null) lost = !SwitchWhenOnlyLive();
                }

                if (mix is null && !Open())
                {
                    EndLiveUnderGate();
                    return null;
                }

                return (mix!.SampleRate, mix.Channels);
            }
        }
        finally
        {
            if (lost) LiveLost?.Invoke();
        }
    }

    /// <summary>Live playing ends: the output closes when nothing plays; a song that plays goes on, and the next open has the normal buffers.</summary>
    public void EndLive()
    {
        lock (gate) EndLiveUnderGate();
    }

    /// <summary>Whether a voice is in the open mix and has not ended.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>True when it plays.</returns>
    public bool Has(IAudioVoice voice) => mix is { } m && m.Contains(voice);

    /// <summary>Gets what stands for the device that is open, or null: another one after it is another object.</summary>
    internal object? Current => mix;

    /// <summary>
    /// Whether nobody reads a voice any more: its device went away, or it ended. It does not come back. A buffer that was on its way is done when this says so, so the voice can
    /// be disposed of. It can wait for a device that opens or closes: never on the thread of the device.
    /// </summary>
    /// <param name="voice">A voice that was added.</param>
    /// <returns>True when it is not read.</returns>
    public bool IsUnread(IAudioVoice voice)
    {
        if (Has(voice)) return false;
        lock (gate) return !Has(voice);   // a close holds the gate until the last buffer is done
    }

    /// <summary>Tells the output that the device of the settings changed: the live sounds move to it when nothing else plays.</summary>
    private void DeviceChosen()
    {
        bool lost;
        lock (gate)
        {
            if (!live || mix is not { } m || !m.OnlyLive) return;   // plain playback takes the device at its next play, as before
            lost = !Reopen(DeviceId);
        }

        if (lost) LiveLost?.Invoke();
    }

    // under the gate: makes the player and hands it the mix; a step the device refuses is a step back, down to the normal output
    private void StartPlayer(MMDevice from, AudioMix made)
    {
        while (true)
        {
            openStep = live ? governor.Current : new LatencyStep(OutputShare.Safe, 0);
            IWavePlayer next = MakePlayer(from, live);
            try
            {
                next.Init(TakeProvider(made));
                output = next;
                openings++;
                if (next is LowLatencyOutput low)
                {
                    low.PlaybackStopped += Stopped;
                    Load.QueueMs = low.QueueMs;
                }
                else
                {
                    Load.QueueMs = 0;
                    if (RaiseSongThread) provider?.RaiseThread();   // LowLatencyOutput has its own thread, in the audio class already
                }

                Load.Reset(Math.Clamp(LatencyMs, 10, 500));
                governor.Opened();
                return;
            }
            catch (InvalidOperationException) when (next is LowLatencyOutput && governor.StepBack())
            {
                provider?.Retire();
                next.Dispose();
            }
        }
    }

    /// <summary>An output of this session with missed buffers is closed (for the tests: the count goes on).</summary>
    /// <param name="missed">Its missed buffers.</param>
    internal void MissedForTests(int missed)
    {
        lock (gate) missedBefore += missed;
    }

    // under the gate: another way to open the device for the same mix. False when that failed or the device has another rate: the output is closed then
    private bool Reopen(string id)
    {
        if (mix is not { } kept) return false;
        if (provider is { } old)
        {
            old.Retire();
            old.WaitIdle();
            retired = old;
            provider = null;
        }

        // the next output may be the normal one, which asks for its whole buffer before it starts: the short rings fill up for it while the device opens
        Load.QueueMs = 0;
        (IWavePlayer? oldOutput, MMDevice? oldDevice) = (output, device);
        started = false;
        if (live) missedBefore += oldOutput is LowLatencyOutput gone ? gone.Missed : Load.Dropouts;   // the count of the person goes on through a fallback
        output = null;
        device = null;
        LetGo(oldOutput, oldDevice);   // first the old one: exclusive mode needs the device to itself
        try
        {
            Opening?.Invoke();
            device = AudioDevices.Open(id);
            WaveFormat format;
            using (AudioClient probe = device.AudioClient) format = probe.MixFormat;
            if (format.SampleRate == kept.SampleRate && Math.Clamp(format.Channels, 1, 8) == kept.Channels)
            {
                StartPlayer(device, kept);
                openId = device.ID;
                if (ReferenceEquals(id, deviceId)) openWanted = id;   // a step back opens the same device again
                output!.Play();
                started = true;
                return true;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidOperationException or ArgumentException or NAudio.MmException)
        {
            // no device, or it refuses every way: closed below
        }

        bool song = !kept.OnlyLive;
        Close(wait: true);
        if (song) Interlocked.Exchange(ref gaveUp, 1);   // it sits in a mix nobody reads: it ends on the next look, also when a device is open again by then
        return false;
    }

    // under the gate: nothing but live sounds (or nothing at all) plays, so a gap is not heard. False when the output was lost
    private bool SwitchWhenOnlyLive()
    {
        if (mix is not { } m || !m.OnlyLive) return true;
        LatencyStep wanted = live ? governor.Current : new LatencyStep(OutputShare.Safe, 0);
        bool small = output is LowLatencyOutput;
        if (wanted.Share == OutputShare.Safe && !small && !(live && DeviceWaits)) return true;   // a device chosen under the song is taken now
        return Reopen(DeviceId);
    }

    private void EndLiveUnderGate()
    {
        if (!live) return;
        live = false;
        if (mix is { } m && m.OnlyLive) Close(wait: false);
        if (output is not LowLatencyOutput) StopWatching();   // a song that plays on in small buffers is still watched: a miss gives it the normal ones
    }

    private void StopWatching()
    {
        watch?.Dispose();
        watch = null;
    }

    // four times a second while the buffers are small (never on the audio thread)
    private void Watch()
    {
        if (Interlocked.Exchange(ref watching, 1) != 0) return;   // a step that takes long is not started twice
        bool lost = false;
        OutputLatencyReport? stepped = null;
        try
        {
            lock (gate)
            {
                if (!live && output is not LowLatencyOutput) StopWatching();
                if (disposed || output is not LowLatencyOutput low || !governor.Observe(low.Missed)) return;
                double before = low.PeriodMs;
                lost = !Reopen(openId);
                // a device whose shortest buffer is its normal one gives the same again: the next step then
                while (!lost && output is LowLatencyOutput same && same.PeriodMs <= before && governor.StepBack()) lost = !Reopen(openId);
                if (!lost) stepped = Report();
            }
        }
        finally
        {
            Volatile.Write(ref watching, 0);
        }

        if (lost) LiveLost?.Invoke();
        else if (stepped is { } report) LatencyStepped?.Invoke(report);
    }

    // the device went away under the live output, on its thread: this only hands the work on
    private void Stopped(object? sender, StoppedEventArgs e) => ThreadPool.QueueUserWorkItem(_ => ReopenOrGiveUp(sender));

    /// <summary>A player with a watch of its own stopped by itself: the device is opened again, and given up when that fails.</summary>
    /// <param name="sender">The player that stopped.</param>
    internal void ReopenOrGiveUp(object? sender)
    {
        lock (gate)
        {
            if (disposed || !ReferenceEquals(sender, output)) return;
            if (Reopen(DeviceId)) return;
            live = false;   // the next request of a live sound starts a new session
            StopWatching();
        }

        LiveLost?.Invoke();
    }

    private OutputLatencyReport Report()
    {
        if (output is LowLatencyOutput low)
        {
            LatencyStep step = openStep;
            return new OutputLatencyReport(step.Share, step.PeriodMs, low.PeriodMs, low.QueueMs, low.MeasuredMs, missedBefore + low.Missed, governor.StepsBack, governor.AfterDropouts, liveSince);
        }

        int ms = Math.Clamp(LatencyMs, 10, 500);
        return live
            ? new OutputLatencyReport(OutputShare.Safe, ms, ms, ms, 0, missedBefore + Load.Dropouts, governor.StepsBack, governor.AfterDropouts, liveSince)
            : new OutputLatencyReport(OutputShare.Safe, ms, ms, ms, 0, Load.Dropouts, 0, false, Load.Since);
    }
}
