using System.Globalization;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A Studio and a transport that write down what the Launchkey asks. A parameter keeps its value until the test changes it, as the song does after an edit.</summary>
internal sealed class FakeLaunchkeyStudio : ILaunchkeyStudio, IStudioTransport
{
    /// <inheritdoc/>
    public event Action? Changed;

    /// <summary>Gets what was asked, in order.</summary>
    public List<string> Log { get; init; } = [];

    /// <inheritdoc/>
    public string? Block { get; set; } = "bass";

    /// <inheritdoc/>
    public RollScale? Scale { get; set; }

    /// <inheritdoc/>
    public double BeatsPerBar { get; set; } = 4;

    /// <inheritdoc/>
    public LaunchkeySet? Clips { get; set; }

    /// <summary>Gets the volumes: true is that of the keys.</summary>
    public Dictionary<bool, LaunchkeyVolume> Volumes { get; } = [];

    /// <inheritdoc/>
    public LaunchkeyVolume? Volume(bool keys) => Volumes.TryGetValue(keys, out LaunchkeyVolume volume) ? volume : null;

    /// <inheritdoc/>
    public void SetVolume(bool keys, double db)
    {
        Volumes[keys] = Volumes[keys] with { Db = db };
        Log.Add($"volume {(keys ? "keys" : "studio")} " + (db == 0 ? 0 : db).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Gets the parameters that MIDI Learn gave to encoders.</summary>
    public Dictionary<int, LaunchkeyKnob> Learned { get; } = [];

    /// <inheritdoc/>
    public LaunchkeyKnob? Mapped(int encoder) => Learned.GetValueOrDefault(encoder);

    /// <inheritdoc/>
    public LaunchkeyTake? Take { get; set; }

    /// <inheritdoc/>
    public bool ToggleTake()
    {
        Log.Add("take");
        if (Take is not { Bars: > 0 } take) return false;
        Take = take with { Playing = !take.Playing };
        return true;
    }

    /// <summary>Gets the parameters per page.</summary>
    public Dictionary<LaunchkeyKnobPage, List<LaunchkeyKnob>> Pages { get; } = Enum.GetValues<LaunchkeyKnobPage>().ToDictionary(p => p, _ => new List<LaunchkeyKnob>());

    /// <summary>Gets or sets the drums that were given to pads, by the note of the pad.</summary>
    public Dictionary<int, int> Drums { get; set; } = [];

    /// <inheritdoc/>
    public int DrumOf(int note) => DrumBy?.Invoke(note) ?? Drums.GetValueOrDefault(note, note);

    /// <summary>Gets or sets what gives the drum of a pad, instead of <see cref="Drums"/>.</summary>
    public Func<int, int>? DrumBy { get; set; }

    /// <summary>Gets the looks of pads that are not simply their drums, by the note of the pad.</summary>
    public Dictionary<int, DrumLook> Looks { get; } = [];

    /// <inheritdoc/>
    public DrumLook? LookOf(int note) => Looks.GetValueOrDefault(note);

    /// <summary>Gets or sets what the loop says when it is moved.</summary>
    public string? Loop { get; set; }

    /// <inheritdoc/>
    public IReadOnlyList<LaunchkeySection> Sections { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the Studio fails at everything the pads and encoders ask.</summary>
    public bool Fails { get; set; }

    /// <inheritdoc/>
    public bool IsPlaying { get; set; }

    /// <inheritdoc/>
    public bool IsRecording { get; set; }

    /// <inheritdoc/>
    public double Tempo { get; set; } = 120;

    /// <inheritdoc/>
    public double PositionBeats { get; set; }

    /// <inheritdoc/>
    public IReadOnlyList<LaunchkeyKnob> Knobs(LaunchkeyKnobPage page) => Fails ? throw new InvalidOperationException("the song is gone") : Pages[page];

    /// <inheritdoc/>
    public string? Turn(string key, double norm, bool final)
    {
        string value = ((int)Math.Floor((norm * 127) + 0.5)).ToString(CultureInfo.InvariantCulture);
        Log.Add((final ? "write " : "turn ") + key + " " + value);
        return value;
    }

    /// <summary>The song has another value now.</summary>
    /// <param name="key">The parameter.</param>
    /// <param name="norm">The position.</param>
    public void Song(string key, double norm)
    {
        foreach (List<LaunchkeyKnob> page in Pages.Values)
        {
            int at = page.FindIndex(k => k.Key == key);
            if (at >= 0) page[at] = page[at] with { Norm = norm };
        }
    }

    /// <inheritdoc/>
    public void Launch(string lane, string clip) => Log.Add($"launch {lane} {clip}");

    /// <inheritdoc/>
    public void LaunchScene(string id) => Log.Add("scene " + id);

    /// <inheritdoc/>
    public void StopClips() => Log.Add("stop clips");

    /// <inheritdoc/>
    public bool? PlaysOwn { get; set; }

    /// <inheritdoc/>
    public string? SwapSound()
    {
        Log.Add("swap");
        PlaysOwn = !PlaysOwn;
        return PlaysOwn == true ? "Violin" : "bass";
    }

    /// <inheritdoc/>
    public string? ChooseBlock(int step)
    {
        Log.Add("choose " + step.ToString(CultureInfo.InvariantCulture));
        return Block is null ? null : Block + step.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public string? MoveLoop(bool end, int steps)
    {
        Log.Add((end ? "loop end " : "loop start ") + steps.ToString(CultureInfo.InvariantCulture));
        return Loop;
    }

    /// <inheritdoc/>
    public string? Zoom(int steps)
    {
        Log.Add("zoom " + steps.ToString(CultureInfo.InvariantCulture));
        return steps > 0 ? "In" : "Out";
    }

    /// <inheritdoc/>
    public void SetTempo(int bpm) => Log.Add("tempo " + bpm.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc/>
    public void Play()
    {
        IsPlaying = true;
        Log.Add("play");
        Changed?.Invoke();
    }

    /// <inheritdoc/>
    public void Stop()
    {
        IsPlaying = false;
        Log.Add("stop");
        Changed?.Invoke();
    }

    /// <inheritdoc/>
    public void ToggleRecord()
    {
        IsRecording = !IsRecording;
        Log.Add("record");
        Changed?.Invoke();
    }

    /// <inheritdoc/>
    public void Seek(double beats) => Log.Add("seek " + beats.ToString(CultureInfo.InvariantCulture));
}
