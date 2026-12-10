namespace Ample.Audio.Voice;

/// <summary>
/// The recording of a sample oscillator or a sample operator: its frames (-1 to 1) and the rate it was recorded at, so that it plays at its own speed
/// whatever the rate of the song (#1839). The twin is the <c>{ frames, rate }</c> of web/lib/voice-files.mjs.
/// </summary>
/// <param name="Frames">The frames, mono.</param>
/// <param name="Rate">The sample rate of the file; 0 (a file that names none) plays at the rate of the song.</param>
public sealed record SampleRecording(double[] Frames, int Rate)
{
    /// <summary>How many frames of the recording one frame at <paramref name="sampleRate"/> moves on: exactly 1 when the rates are the same.</summary>
    /// <param name="sampleRate">The rate the recording is played at.</param>
    /// <returns>The speed.</returns>
    public double Speed(int sampleRate) => Rate <= 0 || Rate == sampleRate ? 1 : (double)Rate / sampleRate;
}
