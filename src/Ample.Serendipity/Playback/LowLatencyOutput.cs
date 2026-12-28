using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The output with small buffers for live playing (plan M25, LK4): WASAPI in shared mode with the period of IAudioClient3, or in exclusive mode. It runs its own
/// thread at the priority Windows gives to audio (MMCSS, "Pro Audio"); the device wakes it once in a period. It keeps two periods of sound waiting, and counts a
/// buffer as missed when the device had run dry. Only <see cref="StudioAudioOutput"/> makes one. A device that refuses makes <see cref="Init"/> throw.
/// </summary>
internal sealed class LowLatencyOutput : IWavePlayer
{
    private const int EventCallback = 0x00040000;
    private const int NotAligned = unchecked((int)0x88890019);
    private const int ClassContextAll = 23;
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(5);

    private readonly string deviceId;
    private readonly LatencyStep step;
    private readonly AutoResetEvent wake = new(false);
    private readonly ManualResetEventSlim opened = new(false);
    private readonly ManualResetEventSlim go = new(false);
    private IWaveProvider? source;
    private Thread? thread;
    private Exception? failure;
    private volatile bool stop;
    private volatile bool playing;
    private int missed;
    private int periodFrames;
    private int queueFrames;
    private int rate;
    private double measuredMs;

    /// <summary>Initializes a new instance of the <see cref="LowLatencyOutput"/> class; nothing opens before <see cref="Init"/>.</summary>
    /// <param name="deviceId">The id of the device.</param>
    /// <param name="step">How to open it.</param>
    public LowLatencyOutput(string deviceId, LatencyStep step)
    {
        this.deviceId = deviceId;
        this.step = step;
    }

    /// <inheritdoc/>
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    /// <summary>Gets the time between two buffers, in milliseconds.</summary>
    public double PeriodMs => rate > 0 ? periodFrames * 1000.0 / rate : 0;

    /// <summary>Gets the sound that waits in the device, in milliseconds.</summary>
    public double QueueMs => rate > 0 ? queueFrames * 1000.0 / rate : 0;

    /// <summary>Gets the time from a buffer that is written to the device that plays it, by the clock of the device; 0 before it is known.</summary>
    public double MeasuredMs => Volatile.Read(ref measuredMs);

    /// <summary>Gets the buffers missed since it opened.</summary>
    public int Missed => Volatile.Read(ref missed);

    /// <inheritdoc/>
    public float Volume { get; set; } = 1f;

    /// <inheritdoc/>
    public PlaybackState PlaybackState => playing ? PlaybackState.Playing : PlaybackState.Stopped;

    /// <inheritdoc/>
    public WaveFormat OutputWaveFormat => source?.WaveFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    /// <inheritdoc/>
    public void Init(IWaveProvider waveProvider)
    {
        source = waveProvider ?? throw new ArgumentNullException(nameof(waveProvider));
        rate = waveProvider.WaveFormat.SampleRate;
        // the device is opened, used and let go on one thread: its COM objects never cross to another one
        thread = new Thread(Run) { IsBackground = true, Name = "AMPLE live audio", Priority = ThreadPriority.Highest };
        thread.Start();
        if (!opened.Wait(OpenLimit))
        {
            stop = true;
            throw new InvalidOperationException("The audio device did not answer.");
        }

        if (failure is { } why) throw new InvalidOperationException("The audio device refused these buffers: " + why.Message, why);
    }

    /// <inheritdoc/>
    public void Play()
    {
        playing = true;
        go.Set();
    }

    /// <inheritdoc/>
    public void Pause() => Stop();

    /// <inheritdoc/>
    public void Stop()
    {
        stop = true;
        playing = false;
        go.Set();
        wake.Set();
        if (thread is { } t && t != Thread.CurrentThread) t.Join(TimeSpan.FromSeconds(2));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        if (thread is { IsAlive: true }) return;   // a driver that hangs keeps its handles: letting them go under it would be worse
        wake.Dispose();
        opened.Dispose();
        go.Dispose();
    }

    // what waits in the device after a fill: two periods, or the whole buffer when that is smaller
    internal static int QueueFor(int period, int bufferFrames) => Math.Min(bufferFrames, Math.Max(1, period) * 2);

    private void Run()
    {
        IAudioClient3? client = null;
        object? service = null, found = null;
        nint task = 0;
        bool started = false;
        try
        {
            uint index = 0;
            task = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref index);
            client = Open(out DeviceSampleFormat format, out int bufferFrames);
            Check(client.GetService(typeof(IAudioRenderClient).GUID, out service));
            IAudioRenderClient render = (IAudioRenderClient)service;
            IAudioClock? clock = client.GetService(typeof(IAudioClock).GUID, out found) >= 0 ? found as IAudioClock : null;
            opened.Set();
            go.Wait();
            if (!stop)
            {
                Loop(client, render, clock, format, bufferFrames, ref started);
            }
        }
#pragma warning disable CA1031 // whatever the driver throws ends this output, never the program; the owner of the output hears it
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failure = ex;
        }
        finally
        {
            bool ran = opened.IsSet;
            playing = false;
            if (started) client?.Stop();
            // each of the three holds the device: one that waits for the garbage collector keeps exclusive mode, and nothing can open the device
            foreach (object? held in new[] { found, service, client })
            {
                if (held is not null) Marshal.FinalReleaseComObject(held);
            }

            if (task != 0) NativeMethods.AvRevertMmThreadCharacteristics(task);
            opened.Set();
            if (ran && !stop) PlaybackStopped?.Invoke(this, new StoppedEventArgs(failure));
        }
    }

    private void Loop(IAudioClient3 client, IAudioRenderClient render, IAudioClock? clock, DeviceSampleFormat format, int bufferFrames, ref bool started)
    {
        int channels = source!.WaveFormat.Channels, sampleBytes = DeviceSamples.BytesOf(format);
        byte[] mix = new byte[bufferFrames * channels * 4], made = new byte[bufferFrames * channels * sampleBytes];
        bool exclusive = step.Share == OutputShare.Exclusive;
        long written = 0, last = 0, limit = (long)(QueueMs * Stopwatch.Frequency / 1000);
        ulong frequency = 0;
        if (clock is not null && clock.GetFrequency(out frequency) < 0) frequency = 0;
        Fill(render, mix, made, format, channels, exclusive ? bufferFrames : queueFrames);
        written += exclusive ? bufferFrames : queueFrames;
        Check(client.Start());
        started = true;
        while (!stop)
        {
            if (!wake.WaitOne(2000)) throw new InvalidOperationException("The audio device stopped asking for sound.");
            if (stop) return;
            int frames = bufferFrames;
            if (exclusive)
            {
                // there is no count of what waits: the device ran dry when the time since the last fill is longer than what was waiting
                long now = Stopwatch.GetTimestamp();
                if (last != 0 && now - last > limit) Interlocked.Increment(ref missed);
                last = now;
            }
            else
            {
                Check(client.GetCurrentPadding(out uint waiting));
                if (waiting == 0) Interlocked.Increment(ref missed);
                frames = Math.Max(0, queueFrames - (int)waiting);
                if (frames == 0) continue;
            }

            Fill(render, mix, made, format, channels, frames);
            written += frames;
            if (frequency > 0) Measure(clock!, frequency, written);
        }
    }

    private void Fill(IAudioRenderClient render, byte[] mix, byte[] made, DeviceSampleFormat format, int channels, int frames)
    {
        Check(render.GetBuffer((uint)frames, out nint into));
        int bytes = frames * channels * 4;
        source!.Read(mix, 0, bytes);
        if (format == DeviceSampleFormat.Float32)
        {
            Marshal.Copy(mix, 0, into, bytes);
        }
        else
        {
            int count = frames * channels * DeviceSamples.BytesOf(format);
            DeviceSamples.Write(MemoryMarshal.Cast<byte, float>(mix.AsSpan(0, bytes)), format, made.AsSpan(0, count));
            Marshal.Copy(made, 0, into, count);
        }

        Check(render.ReleaseBuffer((uint)frames, 0));
    }

    // what was written and not yet played, by the clock of the device, smoothed
    private void Measure(IAudioClock clock, ulong frequency, long written)
    {
        if (clock.GetPosition(out ulong position, out _) < 0 || position == 0) return;
        double waiting = (written / (double)rate) - (position / (double)frequency);
        if (waiting is < 0 or > 1) return;
        double before = measuredMs, now = waiting * 1000;
        Volatile.Write(ref measuredMs, before == 0 ? now : before + ((now - before) * 0.02));
    }

    private IAudioClient3 Open(out DeviceSampleFormat format, out int bufferFrames)
    {
        IAudioClient3 client = Activate();
        try
        {
            if (step.Share == OutputShare.Exclusive) format = OpenExclusive(ref client);
            else
            {
                format = DeviceSampleFormat.Float32;
                OpenShared(client);
            }

            Check(client.GetBufferSize(out uint size));
            bufferFrames = (int)size;
            if (step.Share == OutputShare.Exclusive) periodFrames = bufferFrames;
            queueFrames = step.Share == OutputShare.Exclusive ? bufferFrames * 2 : QueueFor(periodFrames, bufferFrames);
            Check(client.SetEventHandle(wake.SafeWaitHandle.DangerousGetHandle()));
            return client;
        }
        catch
        {
            Marshal.FinalReleaseComObject(client);
            throw;
        }
    }

    private IAudioClient3 Activate()
    {
        IMMDeviceEnumerator devices = Enumerator();
        try
        {
            Check(devices.GetDevice(deviceId, out nint found));
            IMMDevice device = Own<IMMDevice>(found);
            try
            {
                Check(device.Activate(typeof(IAudioClient3).GUID, ClassContextAll, 0, out object made));
                return (IAudioClient3)made;
            }
            finally
            {
                Marshal.FinalReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(devices);
        }
    }

    // Windows gives every caller in the program the same enumerator, and .NET one object for it, with the type of who asked first. NAudio lists the devices with a type
    // of its own, so a plain "new" fails while such a list is open; an object of our own does not, and letting it go does not take it from another reader
    private static IMMDeviceEnumerator Enumerator()
    {
        Check(NativeMethods.CoCreateInstance(EnumeratorClass, 0, ClassContextAll, typeof(IMMDeviceEnumerator).GUID, out nint made));
        return Own<IMMDeviceEnumerator>(made);
    }

    // takes over a reference as an object of our own. A device can be the same object for everybody who asks (in Wine it is), and .NET then has one object for it that NAudio
    // holds too: letting that one go for good broke the device of the caller
    private static T Own<T>(nint reference)
    {
        try
        {
            return (T)Marshal.GetUniqueObjectForIUnknown(reference);
        }
        finally
        {
            Marshal.Release(reference);
        }
    }

    // the format of the mix of Windows is the format of our mix (32-bit float at the rate and channels of the device), so nothing is converted
    private void OpenShared(IAudioClient3 client)
    {
        Check(client.GetMixFormat(out nint format));
        try
        {
            int channels = Marshal.ReadInt16(format, 2), mixRate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
            WaveFormat ours = source!.WaveFormat;
            if (channels != ours.Channels || mixRate != ours.SampleRate || bits != 32)
            {
                throw new InvalidOperationException("the format of the device changed");
            }

            Check(client.GetSharedModeEnginePeriod(format, out uint normal, out uint unit, out uint least, out uint most));
            periodFrames = PeriodFor(step.PeriodMs, rate, (int)unit, (int)least, (int)most, (int)normal);
            Check(client.InitializeSharedAudioStream(EventCallback, (uint)periodFrames, format, 0));
        }
        finally
        {
            Marshal.FreeCoTaskMem(format);
        }
    }

    /// <summary>The period to ask of the shared engine: a whole number of its units, not under its least nor over its most.</summary>
    /// <param name="wantedMs">The wanted time, 0 for the shortest.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="unit">The frames a period is a multiple of.</param>
    /// <param name="least">The shortest period.</param>
    /// <param name="most">The longest one.</param>
    /// <param name="normal">The normal one, for an engine that gives no units.</param>
    /// <returns>The frames.</returns>
    internal static int PeriodFor(double wantedMs, int rate, int unit, int least, int most, int normal)
    {
        if (unit <= 0 || least <= 0 || most < least) return Math.Max(1, normal);
        if (wantedMs <= 0) return least;
        int units = (int)Math.Ceiling(wantedMs * rate / 1000 / unit);
        return Math.Clamp(units * unit, least, most);
    }

    private DeviceSampleFormat OpenExclusive(ref IAudioClient3 client)
    {
        WaveFormat ours = source!.WaveFormat;
        foreach (DeviceSampleFormat format in DeviceSamples.Order)
        {
            byte[] described = DeviceSamples.Describe(format, ours.SampleRate, ours.Channels);
            GCHandle held = GCHandle.Alloc(described, GCHandleType.Pinned);
            try
            {
                nint wave = held.AddrOfPinnedObject();
                if (client.IsFormatSupported(1, wave, 0) != 0) continue;
                Check(client.GetDevicePeriod(out _, out long least));
                long period = Math.Max(least, (long)(step.PeriodMs * 10_000));
                int result = client.Initialize(1, EventCallback, period, period, wave, 0);
                if (result == NotAligned)
                {
                    // the buffer must be a whole number of the device's blocks: it tells how many, and a new client is opened with that
                    Check(client.GetBufferSize(out uint aligned));
                    period = (long)Math.Round(10_000_000.0 * aligned / ours.SampleRate);
                    Marshal.FinalReleaseComObject(client);
                    client = Activate();
                    result = client.Initialize(1, EventCallback, period, period, wave, 0);
                }

                Check(result);
                return format;
            }
            finally
            {
                held.Free();
            }
        }

        throw new InvalidOperationException("the device takes none of the formats at this rate");
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    private static class NativeMethods
    {
        [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern nint AvSetMmThreadCharacteristics(string task, ref uint index);

        [DllImport("avrt.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AvRevertMmThreadCharacteristics(nint handle);

        [DllImport("ole32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int CoCreateInstance(in Guid type, nint outer, int context, in Guid wanted, out nint made);
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int flow, int states, out nint devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out nint device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate([MarshalAs(UnmanagedType.LPStruct)] Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    }

    // IAudioClient, IAudioClient2 and IAudioClient3 in one: the methods in the order of audioclient.h
    [ComImport]
    [Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient3
    {
        [PreserveSig]
        int Initialize(int share, int flags, long duration, long period, nint format, nint session);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int share, nint format, nint closest);

        [PreserveSig]
        int GetMixFormat(out nint format);

        [PreserveSig]
        int GetDevicePeriod(out long normal, out long least);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(nint handle);

        [PreserveSig]
        int GetService([MarshalAs(UnmanagedType.LPStruct)] Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);

        [PreserveSig]
        int IsOffloadCapable(int category, out int capable);

        [PreserveSig]
        int SetClientProperties(nint properties);

        [PreserveSig]
        int GetBufferSizeLimits(nint format, int eventDriven, out long least, out long most);

        [PreserveSig]
        int GetSharedModeEnginePeriod(nint format, out uint normal, out uint unit, out uint least, out uint most);

        [PreserveSig]
        int GetCurrentSharedModeEnginePeriod(out nint format, out uint period);

        [PreserveSig]
        int InitializeSharedAudioStream(int flags, uint period, nint format, nint session);
    }

    [ComImport]
    [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint frames, out nint data);

        [PreserveSig]
        int ReleaseBuffer(uint frames, int flags);
    }

    [ComImport]
    [Guid("CD63314F-3FBA-4A1B-812C-EF96358728E7")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClock
    {
        [PreserveSig]
        int GetFrequency(out ulong frequency);

        [PreserveSig]
        int GetPosition(out ulong position, out ulong counter);
    }
}
