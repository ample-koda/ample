namespace Ample.Language;

/// <summary>
/// How an <c>import-audio</c> or <c>ambience</c> block reads its file.
/// From ample 4 on (<c>file-read exact</c>, the default) a stereo file stays stereo at every sample rate and in every format, in a build and in a
/// preview build, and a file at another rate than the song goes through a windowed sinc. Up to ample 3 only a 16-bit file at the rate of the song, and one of 24 bits or more at that rate that
/// plays once, stayed stereo; every other file was mixed to one channel and read with straight lines between its samples, in steps rounded down (a long file came a little late at its end).
/// <c>file-read ample-legacy-v0.3.2</c> keeps that for one block. The browser twin is <c>readsFileExactly</c> in <c>web/lib/sound-words.mjs</c>. @ample:file-read
/// </summary>
public static class FileRead
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "file-read";

    /// <summary>The word for the reading that keeps both channels (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing keeps both channels.</summary>
    public const int ExactFrom = 4;

    /// <summary>
    /// The rule. It holds for every block with a file: what the file is does not stand in the song, and a preview build (22,050 Hz) has another rate than nearly every file.
    /// </summary>
    public static readonly SoundWord Word =
        new(Parameter, Exact, Legacy, ExactFrom, new HashSet<string>(StringComparer.Ordinal) { "import-audio", "ambience" }, _ => true);
}
