using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;

namespace Ample.Serendipity.MidiLive;

/// <summary>One message as the monitor shows it. The texts are made once, when it is taken from the queue.</summary>
public sealed record MidiRow
{
    /// <summary>Gets the seconds since the monitor started.</summary>
    public required double At { get; init; }

    /// <summary>Gets the seconds as text.</summary>
    public required string Seconds { get; init; }

    /// <summary>Gets the time of the day.</summary>
    public required string ClockTime { get; init; }

    /// <summary>Gets a value indicating whether the Studio sent it.</summary>
    public bool Out { get; init; }

    /// <summary>Gets the direction as a word.</summary>
    public string Direction => Out ? "out" : "in";

    /// <summary>Gets the device.</summary>
    public required string Device { get; init; }

    /// <summary>Gets the port.</summary>
    public required string Port { get; init; }

    /// <summary>Gets the channel, 0 for a message of the whole port.</summary>
    public int Number { get; init; }

    /// <summary>Gets the channel as text.</summary>
    public string Channel => Number == 0 ? string.Empty : Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets what kind of message it is.</summary>
    public required string Type { get; init; }

    /// <summary>Gets what it says.</summary>
    public required string Data { get; init; }

    /// <summary>Gets its bytes; a long message is cut off.</summary>
    public required string Bytes { get; init; }

    /// <summary>Gets all bytes of a system exclusive message, or an empty text.</summary>
    public string Whole { get; init; } = string.Empty;

    /// <summary>Gets the line of the log.</summary>
    public required string Line { get; init; }

    /// <summary>Gets the line of an export: every column, with all bytes.</summary>
    public string Export => string.Join('\t', Seconds, ClockTime, Direction, Device, Port, Channel, Type, Data, Whole.Length > 0 ? Whole : Bytes);
}

/// <summary>The lines of the MIDI monitor. Pure.</summary>
public static class MidiLines
{
    /// <summary>The most bytes of a system exclusive message that are kept.</summary>
    public const int MostKeptBytes = 1024;

    /// <summary>The most bytes of a system exclusive message a line shows.</summary>
    public const int MostBytes = 64;

    /// <summary>A message as a line: the seconds since the start, the port, the channel, what it is and its bytes, with a tab between them.</summary>
    /// <param name="message">The message.</param>
    /// <param name="seconds">The seconds since the monitor started.</param>
    /// <returns>The line.</returns>
    public static string Of(LiveMidiMessage message, double seconds)
    {
        Span<byte> bytes = stackalloc byte[3];
        int length = MidiDecoder.Write(message, bytes);
        string channel = message.Channel == 0 ? "-" : "ch " + message.Channel.ToString(CultureInfo.InvariantCulture);
        return string.Join('\t', Time(seconds), message.Port, channel, Text(message), Hex(bytes[..length]));
    }

    /// <summary>A system exclusive message as a line.</summary>
    /// <param name="port">The port.</param>
    /// <param name="bytes">F0 to F7.</param>
    /// <param name="seconds">The seconds since the monitor started.</param>
    /// <returns>The line.</returns>
    public static string Of(string port, byte[] bytes, double seconds)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string shown = Hex(bytes.AsSpan(0, Math.Min(bytes.Length, MostBytes))) + (bytes.Length > MostBytes ? " …" : string.Empty);
        return string.Join('\t', Time(seconds), port, "-", string.Create(CultureInfo.InvariantCulture, $"system exclusive, {bytes.Length} bytes"), shown);
    }

    /// <summary>What a message is, in words.</summary>
    /// <param name="message">The message.</param>
    /// <returns>For example "note on C4 (60) velocity 100".</returns>
    public static string Text(LiveMidiMessage message)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        string note = string.Create(c, $"{VirtualKeys.PitchName(message.Number)} ({message.Number})");
        return message.Kind switch
        {
            LiveMidiKind.NoteOn => string.Create(c, $"note on {note} velocity {message.Value}"),
            LiveMidiKind.NoteOff => string.Create(c, $"note off {note} velocity {message.Value}"),
            LiveMidiKind.PolyPressure => string.Create(c, $"pressure {note} {message.Value}"),
            LiveMidiKind.ChannelPressure => string.Create(c, $"channel pressure {message.Value}"),
            LiveMidiKind.Control => string.Create(c, $"controller {message.Number} value {message.Value}"),
            LiveMidiKind.Program => string.Create(c, $"program {message.Value}"),
            LiveMidiKind.Bend => string.Create(c, $"pitch bend {message.Value - MidiDecoder.BendMiddle}"),
            LiveMidiKind.SongPosition => string.Create(c, $"song position {message.Value}"),
            LiveMidiKind.Clock => "clock",
            LiveMidiKind.Start => "start",
            LiveMidiKind.Continue => "continue",
            _ => "stop",
        };
    }

    /// <summary>What kind of message it is, for the column and the filter.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The words.</returns>
    public static string TypeOf(LiveMidiKind kind) => kind switch
    {
        LiveMidiKind.NoteOn => "Note on",
        LiveMidiKind.NoteOff => "Note off",
        LiveMidiKind.PolyPressure or LiveMidiKind.ChannelPressure => "Pressure",
        LiveMidiKind.Control => "Control",
        LiveMidiKind.Program => "Program",
        LiveMidiKind.Bend => "Bend",
        LiveMidiKind.SongPosition => "Position",
        LiveMidiKind.Clock => "Clock",
        LiveMidiKind.Start => "Start",
        LiveMidiKind.Continue => "Continue",
        _ => "Stop",
    };

    /// <summary>What a message says, in the units a person thinks in.</summary>
    /// <param name="message">The message.</param>
    /// <param name="bendRange">How far the wheel bends, in semitones.</param>
    /// <returns>For example "C4  velocity 100" or "+50 %  (+1 st)".</returns>
    public static string DataOf(LiveMidiMessage message, double bendRange = 2)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        string note = VirtualKeys.PitchName(message.Number);
        double wheel = (message.Value - MidiDecoder.BendMiddle) / (double)(message.Value > MidiDecoder.BendMiddle ? MidiDecoder.BendMiddle - 1 : MidiDecoder.BendMiddle);
        return message.Kind switch
        {
            LiveMidiKind.NoteOn or LiveMidiKind.NoteOff => string.Create(c, $"{note}  velocity {message.Value}"),
            LiveMidiKind.PolyPressure => string.Create(c, $"{note}  {message.Value}"),
            LiveMidiKind.ChannelPressure => string.Create(c, $"channel  {message.Value}"),
            LiveMidiKind.Control when message.Number == MidiDecoder.Sustain => string.Create(c, $"CC 64 sustain  {message.Value}"),
            LiveMidiKind.Control => string.Create(c, $"CC {message.Number}  {message.Value}"),
            LiveMidiKind.Program => string.Create(c, $"{message.Value + 1}"),
            LiveMidiKind.Bend => string.Create(c, $"{wheel * 100:+0;-0;0} %  ({wheel * bendRange:+0.##;-0.##;0} st)"),
            LiveMidiKind.SongPosition => string.Create(c, $"beat {(message.Value / 4.0) + 1:0.##}"),
            _ => string.Empty,
        };
    }

    /// <summary>A message as a row.</summary>
    /// <param name="message">The message.</param>
    /// <param name="sysEx">The bytes of a system exclusive message, or null.</param>
    /// <param name="sent">Whether the Studio sent it.</param>
    /// <param name="seconds">The seconds since the monitor started.</param>
    /// <param name="at">The time of the day.</param>
    /// <param name="bendRange">How far the wheel bends, in semitones.</param>
    /// <returns>The row.</returns>
    public static MidiRow RowOf(LiveMidiMessage message, byte[]? sysEx, bool sent, double seconds, DateTime at, double bendRange = 2)
    {
        Span<byte> bytes = stackalloc byte[3];
        string line = sysEx is null ? Of(message, seconds) : Of(message.Port, sysEx, seconds);
        return new MidiRow
        {
            At = seconds,
            Seconds = Time(seconds),
            ClockTime = at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
            Out = sent,
            Port = message.Port,
            Device = MidiPortNames.DeviceOf(message.Port),
            Number = sysEx is null ? message.Channel : 0,
            Type = sysEx is null ? TypeOf(message.Kind) : "SysEx",
            Data = sysEx is null ? DataOf(message, bendRange) : string.Create(CultureInfo.InvariantCulture, $"{sysEx.Length} bytes"),
            Bytes = sysEx is null ? Hex(bytes[..MidiDecoder.Write(message, bytes)]) : line[(line.LastIndexOf('\t') + 1)..],
            Whole = sysEx is null ? string.Empty : sysEx.Length <= MostKeptBytes ? Hex(sysEx)
                : string.Create(CultureInfo.InvariantCulture, $"{Hex(sysEx.AsSpan(0, MostKeptBytes))} … ({sysEx.Length} bytes)"),
            Line = sent ? line + "\tout" : line,
        };
    }

    private static string Time(double seconds) => seconds.ToString("0.000", CultureInfo.InvariantCulture);

    private static string Hex(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length * 3);
        foreach (byte b in bytes) text.Append(text.Length > 0 ? " " : string.Empty).Append(b.ToString("X2", CultureInfo.InvariantCulture));
        return text.ToString();
    }
}

/// <summary>
/// Listens to the ports for the MIDI monitor (LK0). The threads of the drivers only put a message in a queue; <see cref="Take"/> makes the lines and appends each
/// one to the log at once. The queue and the log are bounded.
/// </summary>
public sealed class MidiMonitor : IDisposable
{
    /// <summary>The most messages that wait for <see cref="Take"/>; more are counted and left out.</summary>
    public const int MostWaiting = 20_000;

    /// <summary>The most characters of a log.</summary>
    public const long MostLog = 50_000_000;

    private readonly IMidiPorts ports;
    private readonly DateTime started = DateTime.Now;
    private readonly double frequency;
    private readonly long start;
    private readonly TextWriter? log;
    private readonly ConcurrentQueue<(LiveMidiMessage Message, byte[]? SysEx, bool Sent)> waiting = [];
    private int count;
    private int dropped;
    private long written;

    /// <summary>Initializes a new instance of the <see cref="MidiMonitor"/> class.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="log">The log, or null for none; it is disposed with the monitor.</param>
    /// <param name="start">Now, in ticks.</param>
    /// <param name="frequency">The ticks in a second.</param>
    public MidiMonitor(IMidiPorts ports, TextWriter? log, long start, double frequency)
    {
        this.ports = ports ?? throw new ArgumentNullException(nameof(ports));
        this.log = log;
        this.start = start;
        this.frequency = frequency;
        ports.Received += Hear;
        ports.SysExReceived += HearSysEx;
        if (ports is MidiPorts both) both.Sent += HearSent;
    }

    /// <summary>Gets or sets whether the clock (24 lines in a quarter note) and what we send to the display of a device (20 pictures a second) are shown.</summary>
    public bool ShowClock { get; set; }

    /// <summary>Gets what gives how far the wheel bends, in semitones.</summary>
    public Func<double> BendRange { get; init; } = () => 2;

    /// <summary>The lines since the last call.</summary>
    /// <returns>The lines, in order.</returns>
    public IReadOnlyList<string> Take() => [.. TakeRows().Select(r => r.Line)];

    /// <summary>The messages since the last call; each one is appended to the log.</summary>
    /// <returns>The messages, in order.</returns>
    public IReadOnlyList<MidiRow> TakeRows()
    {
        List<MidiRow> rows = [];
        // as many as were there at the start: a device that never stops cannot keep the window here
        for (int left = Volatile.Read(ref count); left > 0 && waiting.TryDequeue(out (LiveMidiMessage Message, byte[]? SysEx, bool Sent) item); left--)
        {
            Interlocked.Decrement(ref count);
            double seconds = (item.Message.Ticks - start) / frequency;
            MidiRow row = MidiLines.RowOf(item.Message, item.SysEx, item.Sent, seconds, started.AddSeconds(seconds), BendRange());
            rows.Add(row);
            Write(row.Line);
        }

        if (Interlocked.Exchange(ref dropped, 0) is > 0 and var lost)
        {
            string line = string.Create(CultureInfo.InvariantCulture, $"{lost} messages were left out.");
            double at = rows.Count > 0 ? rows[^1].At : 0;
            rows.Add(new MidiRow
            {
                At = at,
                Seconds = string.Empty,
                ClockTime = string.Empty,
                Device = string.Empty,
                Port = string.Empty,
                Type = string.Empty,
                Data = line,
                Bytes = string.Empty,
                Line = line,
            });
            Write(line);
        }

        Flush();
        return rows;
    }

    /// <summary>Writes a line of its own to the log (the ports that are open).</summary>
    /// <param name="line">The line.</param>
    public void Note(string line)
    {
        Write(line);
        Flush();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ports.Received -= Hear;
        ports.SysExReceived -= HearSysEx;
        if (ports is MidiPorts both) both.Sent -= HearSent;
        Take();
        log?.Dispose();
    }

    private void Hear(LiveMidiMessage message)
    {
        if (message.Kind != LiveMidiKind.Clock || ShowClock) Put(message, null, false);
    }

    // on the thread that sends
    private void HearSent(string port, byte[] bytes)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (bytes[0] == 0xF0 && !ShowClock && MidiPortNames.IsControlPort(port)) return;
        if (bytes[0] == 0xF0) Put(new LiveMidiMessage(port, LiveMidiKind.Stop, 0, 0, 0, now), bytes, true);
        else if (MidiDecoder.Read(port, bytes[0] | (bytes.Length > 1 ? bytes[1] << 8 : 0) | (bytes.Length > 2 ? bytes[2] << 16 : 0), now) is { } message
            && (message.Kind != LiveMidiKind.Clock || ShowClock)) Put(message, null, true);
    }

    private void HearSysEx(string port, byte[] bytes) => Put(new LiveMidiMessage(port, LiveMidiKind.Stop, 0, 0, 0, System.Diagnostics.Stopwatch.GetTimestamp()), bytes, false);

    private void Put(LiveMidiMessage message, byte[]? sysEx, bool sent)
    {
        if (Interlocked.Increment(ref count) > MostWaiting)
        {
            Interlocked.Decrement(ref count);
            Interlocked.Increment(ref dropped);
            return;
        }

        waiting.Enqueue((message, sysEx, sent));
    }

    private void Write(string line)
    {
        if (log is null || written > MostLog) return;
        written += line.Length + 2;
        try
        {
            log.WriteLine(written > MostLog ? "The log is full." : line);
        }
        catch (IOException)
        {
            written = MostLog + 1;   // a full disk: the monitor goes on without a log
        }
    }

    // the lines of one look are in the file at once: a flush for each of 200 lines would hold the window
    private void Flush()
    {
        try
        {
            log?.Flush();
        }
        catch (IOException)
        {
            written = MostLog + 1;
        }
    }
}
