using System.Globalization;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>The steps of the measurement with a cable.</summary>
public enum GuideStep
{
    /// <summary>It is not open.</summary>
    Closed,

    /// <summary>1: the cable.</summary>
    Cable,

    /// <summary>2: the speakers.</summary>
    Speakers,

    /// <summary>3: it plays and records.</summary>
    Measuring,

    /// <summary>4: the round trip.</summary>
    Result,

    /// <summary>4: no round trip, and why.</summary>
    Failed,
}

/// <summary>
/// The guided measurement of the round trip (plan M25, UX part 6): what each step says and does, without a window. No click sounds before the person pressed Measure in
/// step 2, and <see cref="Stop"/> (Cancel, Esc, the window that closes) ends the clicks at once.
/// </summary>
public sealed class LoopbackGuide
{
    /// <summary>The most the clicks may differ for a correction, in milliseconds.</summary>
    public const double MostSpreadMs = 1;

    private readonly ILoopbackMachine machine;
    private readonly SynchronizationContext? home;
    private CancellationTokenSource? running;

    /// <summary>Initializes a new instance of the <see cref="LoopbackGuide"/> class.</summary>
    /// <param name="machine">Plays and records.</param>
    public LoopbackGuide(ILoopbackMachine machine)
    {
        this.machine = machine ?? throw new ArgumentNullException(nameof(machine));
        home = SynchronizationContext.Current;
    }

    /// <summary>Raised when the step, the text or the progress changed, on the thread it was made on.</summary>
    public event Action? Changed;

    /// <summary>Raised when a round trip was measured.</summary>
    public event Action<LoopbackResult>? Measured;

    /// <summary>Gets the step.</summary>
    public GuideStep Step { get; private set; }

    /// <summary>Gets the measured clicks that were played, 0 to <see cref="LoopbackTest.Clicks"/>.</summary>
    public int Played { get; private set; }

    /// <summary>Gets the level of the clicks now, in dB.</summary>
    public double LevelDb { get; private set; } = LoopbackTest.QuietestDb;

    /// <summary>Gets the last result, or null.</summary>
    public LoopbackResult? Result { get; private set; }

    /// <summary>Gets the head of the step.</summary>
    public string Head => Step switch
    {
        GuideStep.Cable => "Step 1 of 4: cable",
        GuideStep.Speakers => "Step 2 of 4: volume",
        GuideStep.Measuring => "Step 3 of 4: measuring",
        GuideStep.Result or GuideStep.Failed => "Step 4 of 4: result",
        _ => string.Empty,
    };

    /// <summary>Gets what the step says.</summary>
    public string Text => Step switch
    {
        GuideStep.Cable => InputName.Length == 0 ? "No input. Connect one, then open this again." : "Connect a cable from an output to this input.",
        GuideStep.Speakers => "Turn the speakers down and take headphones off: the click can be loud. It starts very quietly and rises until it is heard.",
        GuideStep.Measuring when Played == 0 => "Finding the level",
        GuideStep.Measuring => N($"Click {Played} of {LoopbackTest.Clicks}"),
        GuideStep.Result when Result is { } result => ResultText(result),
        GuideStep.Failed => ProblemText(Result?.Problem ?? LoopbackProblem.NothingHeard, InputName),
        _ => string.Empty,
    };

    /// <summary>Gets the levels of the clicks, for a tooltip.</summary>
    public static string LevelsText => N($"From {LoopbackTest.QuietestDb:0} to {LoopbackTest.LoudestDb:0} dB under full scale at most");

    /// <summary>Gets the inputs, the default one of Windows first.</summary>
    public IReadOnlyList<(string Id, string Name)> Inputs { get; private set; } = [];

    /// <summary>Gets the name of the input that is used, or an empty text when there is none.</summary>
    public string InputName => Inputs.Count == 0 ? string.Empty : (Inputs.FirstOrDefault(i => i.Id == machine.InputId) is { Name: not null } chosen ? chosen : Inputs[0]).Name;

    /// <summary>Gets the correction the result gives, or null when it gives none: the input is not known, or the clicks differ too much.</summary>
    public double? Correction => Step == GuideStep.Result && Result is { RoundTripMs: { } trip, SpreadMs: <= MostSpreadMs, Output: { InputMs: { } input } on }
        ? CorrectionOf(trip, input, on.LatencyMs)
        : null;

    /// <summary>What a measurement says.</summary>
    /// <param name="result">The measurement.</param>
    /// <returns>The text.</returns>
    public static string ResultText(LoopbackResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.RoundTripMs is not { } trip) return string.Empty;
        string trips = N($"Round trip {trip:0.0} ms (measured). ");
        if (result.SpreadMs > MostSpreadMs) return trips + N($"The clicks differ by {result.SpreadMs:0.0} ms: too much for a correction. Close other programs, then measure again.");
        if (result.Output.InputMs is not { } input)
        {
            double least = Math.Min(trip, result.Output.LatencyMs);
            return trips + N($"The output latency is between {least:0.0} and {trip:0.0} ms: the driver does not tell how much of it is the input.");
        }

        string found = trips + N($"Input {input:0.0} ms (estimated, from the driver), so the output latency is {Math.Max(0, trip - input):0.0} ms (estimated).");
        return CorrectionOf(trip, input, result.Output.LatencyMs) > 0 ? found : found + N($" A take already takes off {result.Output.LatencyMs:0.0} ms: no correction is needed.");
    }

    /// <summary>Chooses the input.</summary>
    /// <param name="id">Its id.</param>
    public void UseInput(string id)
    {
        machine.InputId = id;
        Changed?.Invoke();
    }

    /// <summary>What went wrong and what to do.</summary>
    /// <param name="problem">The problem.</param>
    /// <param name="input">The name of the input.</param>
    /// <returns>The text.</returns>
    public static string ProblemText(LoopbackProblem problem, string input = "") => problem switch
    {
        LoopbackProblem.TooLoud => "The input is too loud. Turn it down and measure again.",
        LoopbackProblem.NoOutput => "No audio output could be opened. Choose another output, then measure again.",
        LoopbackProblem.NoInput => "No recording device could be opened. Connect one or allow the microphone in Windows, then measure again.",
        LoopbackProblem.SongPlays => "The Studio plays something. Stop it, then measure again.",
        LoopbackProblem.OutputChanged => "The output changed during the measurement. Measure again.",
        _ => $"No click came back{(input.Length > 0 ? " on " + input : string.Empty)}. Check the cable and the input, then measure again.",
    };

    /// <summary>
    /// The latency correction of a take that follows from a round trip: the output latency (the round trip without the input, which a MIDI key does not go through) over
    /// what the take takes off already.
    /// </summary>
    /// <param name="roundTripMs">The round trip.</param>
    /// <param name="inputMs">The delay of the input.</param>
    /// <param name="outputMs">The output latency in use.</param>
    /// <returns>Whole milliseconds, 0 to 500.</returns>
    public static double CorrectionOf(double roundTripMs, double inputMs, double outputMs)
    {
        double left = roundTripMs - inputMs - outputMs;
        return double.IsFinite(left) ? Math.Round(Math.Clamp(left, 0, 500)) : 0;
    }

    /// <summary>Opens it at step 1. Nothing sounds.</summary>
    /// <returns>Done when the inputs are listed.</returns>
    public async Task OpenAsync()
    {
        if (Step == GuideStep.Measuring) return;
        Result = null;
        Go(GuideStep.Cable);
        Inputs = await Task.Run(machine.Inputs).ConfigureAwait(true);
        if (Inputs.All(i => i.Id != machine.InputId)) machine.InputId = Inputs.Count > 0 ? Inputs[0].Id : string.Empty;
        Changed?.Invoke();
    }

    /// <summary>Goes on: from 1 to 2, from 2 to the measurement, from a failure back to 2.</summary>
    /// <returns>Done when the measurement ended.</returns>
    public Task NextAsync()
    {
        switch (Step)
        {
            case GuideStep.Cable when Inputs.Count == 0:
                return Task.CompletedTask;
            case GuideStep.Cable:
            case GuideStep.Failed:
                Go(GuideStep.Speakers);
                return Task.CompletedTask;
            case GuideStep.Speakers:
                return MeasureAsync();
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>Ends it: the clicks stop at once and the guide closes.</summary>
    public void Stop()
    {
        running?.Cancel();
        running = null;
        Go(GuideStep.Closed);
    }

    private static string N(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private async Task MeasureAsync()
    {
        using CancellationTokenSource mine = new();
        running = mine;
        (Played, LevelDb) = (0, LoopbackTest.QuietestDb);
        Go(GuideStep.Measuring);
        LoopbackResult found;
        try
        {
            found = await Task.Run(() => LoopbackTest.RunAsync(machine, new Told(this, mine), mine.Token), mine.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;   // Stop closed it
        }
#pragma warning disable CA1031 // whatever the devices throw: the person reads that it failed and can try again
        catch (Exception)
#pragma warning restore CA1031
        {
            found = new LoopbackResult(null, 0, 0, 0, LoopbackProblem.NoInput);
        }

        if (!ReferenceEquals(running, mine)) return;
        running = null;
        Result = found;
        if (found.RoundTripMs is not null) Measured?.Invoke(found);
        Go(found.RoundTripMs is null ? GuideStep.Failed : GuideStep.Result);
    }

    private void Go(GuideStep step)
    {
        Step = step;
        Changed?.Invoke();
    }

    private void Tell(CancellationTokenSource of, LoopbackProgress value)
    {
        if (!ReferenceEquals(running, of)) return;
        (LevelDb, Played) = (value.LevelDb, value.Clicks);
        Changed?.Invoke();
    }

    private sealed class Told(LoopbackGuide guide, CancellationTokenSource of) : IProgress<LoopbackProgress>
    {
        public void Report(LoopbackProgress value)
        {
            if (guide.home is { } home) home.Post(_ => guide.Tell(of, value), null);
            else guide.Tell(of, value);
        }
    }
}
