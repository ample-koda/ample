using System.Runtime.InteropServices;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>An input of Windows with the calls of WinMM faked: every buffer goes back, and an input that closes leaves nothing with the driver. No port is opened.</summary>
public sealed class WindowsMidiInputTests
{
    private const int Data = 0x3C3, LongData = 0x3C4, LongError = 0x3C6, StillPlaying = 65;   // mmsystem.h

    [Fact]
    public void Short_messages_and_whole_and_incomplete_long_ones_come_in_for_as_long_as_it_is_open()
    {
        Driver driver = new();
        List<int> shorts = [];
        List<string> longs = [];
        using (WindowsMidiInput input = new(driver, 0, shorts.Add, m => longs.Add(Convert.ToHexString(m))))
        {
            driver.Raise(Data, new IntPtr(0x643C90));
            for (int i = 0; i < 10; i++) driver.Give(LongError, [0xF0, 0x09, 0x7F]);   // more than there are buffers: each one goes back
            driver.Give(LongData, [0xF0, 0x01, 0xF7]);
            Assert.Equal(4, driver.Queued.Count);
        }

        Assert.Equal([0x643C90], shorts);
        Assert.Equal([.. Enumerable.Repeat("F0097FF7", 10), "F001F7"], longs);
        Assert.True(driver.Closed);
        Assert.Empty(driver.Prepared);
    }

    // a buffer that goes back after the reset keeps the port open in Windows, which then calls something that is no longer in memory
    [Fact]
    public async Task Closing_waits_for_a_message_that_is_handing_its_buffer_back()
    {
        Driver driver = new();
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WindowsMidiInput input = new(driver, 0, _ => { }, _ => { }, insideMs: Timeout.Infinite) { Waits = () => waits.TrySetResult() };
        using ManualResetEventSlim adding = new(), go = new();
        driver.WhenAdding = () =>
        {
            adding.Set();
            go.Wait();
        };
        Task message = Task.Run(() => driver.Give(LongData, [0xF0, 0xF7]));
        adding.Wait();
        Task closing = Task.Run(input.Dispose);
        Assert.Same(waits.Task, await Task.WhenAny(waits.Task, driver.WasReset.Task));   // signals and no clock: without the wait the reset comes first
        Assert.False(driver.WasReset.Task.IsCompleted);
        go.Set();
        await Task.WhenAll(message, closing);
        Assert.True(driver.Closed);
        Assert.Empty(driver.Queued);
        Assert.Empty(driver.Prepared);
    }

    [Fact]
    public async Task Closing_does_not_wait_for_ever_for_a_listener_that_does_not_come_back()
    {
        Driver driver = new();
        using ManualResetEventSlim listening = new(), go = new();
        WindowsMidiInput input = new(
            driver,
            0,
            _ =>
            {
                listening.Set();
                go.Wait();
            },
            _ => { },
            insideMs: 0);
        Task message = Task.Run(() => driver.Raise(Data, new IntPtr(0xF8)));
        listening.Wait();
        input.Dispose();   // comes back while the listener is still busy
        Assert.True(driver.Closed);
        go.Set();
        await message;
    }

    [Fact]
    public void A_listener_that_closes_the_input_does_not_wait_for_itself()
    {
        Driver driver = new();
        WindowsMidiInput? input = null;
        input = new WindowsMidiInput(driver, 0, _ => input!.Dispose(), _ => { });
        driver.Raise(Data, new IntPtr(0xF8));
        driver.IsClosed.Wait();   // on another thread, whenever that gets its turn
        Assert.Empty(driver.Prepared);
    }

    [Fact]
    public void Closing_is_tried_once_more_and_an_input_that_stays_open_stays_in_memory()
    {
        int kept = WindowsMidiInput.KeptOpen;
        Driver once = new() { Refusals = 1 };
        new WindowsMidiInput(once, 0, _ => { }, _ => { }).Dispose();
        Assert.True(once.Closed);
        Assert.Equal(kept, WindowsMidiInput.KeptOpen);
        Driver never = new() { Refusals = 9 };
        int heard = 0;
        new WindowsMidiInput(never, 0, _ => heard++, _ => { }).Dispose();
        Assert.Equal(kept + 1, WindowsMidiInput.KeptOpen);
        never.Raise(Data, new IntPtr(0xF8));   // Windows can still call it
        Assert.Equal(0, heard);
    }

    [Theory]
    [InlineData("prepare")]
    [InlineData("add")]
    [InlineData("start")]
    public void An_input_that_fails_halfway_is_closed_again(string at)
    {
        Driver driver = new() { FailsAt = at };
        Assert.Throws<MidiPortException>(() => new WindowsMidiInput(driver, 0, _ => { }, _ => { }));
        Assert.True(driver.Closed);
        Assert.Empty(driver.Prepared);
        Assert.Empty(driver.Queued);
    }

    // the clean-up of the memory after a build stops the whole Studio for a moment: never while a key is down
    [Fact]
    public void A_key_of_a_device_is_told_until_it_goes_up_or_the_input_closes()
    {
        const int note = 0x90 | (60 << 8) | (100 << 16), off = 0x80 | (60 << 8);
        StudioActivity activity = new(TimeProvider.System);
        Driver driver = new();
        List<int> heard = [];
        IDisposable input = WindowsMidiBackend.OpenInput(driver, 0, heard.Add, _ => { }, activity);
        Assert.Null(activity.Now(TimeSpan.Zero));
        driver.Raise(0x3C3, note);
        Assert.Equal("keys", activity.Now(TimeSpan.Zero));
        driver.Raise(0x3C3, off);
        Assert.Null(activity.Now(TimeSpan.Zero));
        Assert.Equal("midi", activity.Now(TimeSpan.FromMinutes(1)));
        driver.Raise(0x3C3, note);
        input.Dispose();
        Assert.Null(activity.Now(TimeSpan.Zero));
        Assert.Equal([note, off, note], heard);
    }

    private sealed class Driver : IMidiInCalls
    {
        private readonly object gate = new();
        private MidiInCallback? callback;

        public List<IntPtr> Queued { get; } = [];

        public List<IntPtr> Prepared { get; } = [];

        public ManualResetEventSlim IsClosed { get; } = new();

        public TaskCompletionSource WasReset { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Closed => IsClosed.IsSet;

        public string? FailsAt { get; init; }

        public int Refusals { get; set; }

        public Action? WhenAdding { get; set; }

        public void Raise(int kind, IntPtr first) => callback!(1, kind, IntPtr.Zero, first, IntPtr.Zero);

        // a long message in the first buffer, as Windows gives it
        public void Give(int kind, byte[] bytes)
        {
            IntPtr header;
            lock (gate)
            {
                header = Queued[0];
                Queued.RemoveAt(0);
            }

            Marshal.Copy(bytes, 0, Marshal.ReadIntPtr(header), bytes.Length);
            Marshal.WriteInt32(header, IntPtr.Size + 4, bytes.Length);
            Raise(kind, header);
        }

        public int Open(out IntPtr handle, int device, MidiInCallback heard)
        {
            (handle, callback) = (1, heard);
            return 0;
        }

        public int Prepare(IntPtr handle, IntPtr header) => Did("prepare", () => Prepared.Add(header));

        public int Unprepare(IntPtr handle, IntPtr header)
        {
            lock (gate)
            {
                if (Queued.Contains(header)) return StillPlaying;
                Prepared.Remove(header);
                return 0;
            }
        }

        public int AddBuffer(IntPtr handle, IntPtr header)
        {
            WhenAdding?.Invoke();
            return Did("add", () => Queued.Add(header));
        }

        public int Start(IntPtr handle) => Did("start", () => { });

        public int Stop(IntPtr handle) => 0;

        public int Reset(IntPtr handle)
        {
            IntPtr[] back;
            lock (gate)
            {
                back = [.. Queued];
                Queued.Clear();
            }

            WasReset.TrySetResult();
            foreach (IntPtr header in back)
            {
                Marshal.WriteInt32(header, IntPtr.Size + 4, 0);
                Raise(LongData, header);   // as Windows does: with nothing in them
            }

            return 0;
        }

        public int Close(IntPtr handle)
        {
            lock (gate) if (Queued.Count > 0 || Refusals-- > 0) return StillPlaying;
            IsClosed.Set();
            return 0;
        }

        private int Did(string what, Action act)
        {
            lock (gate)
            {
                if (what == FailsAt) return 7;   // MMSYSERR_NOMEM
                act();
                return 0;
            }
        }
    }
}
