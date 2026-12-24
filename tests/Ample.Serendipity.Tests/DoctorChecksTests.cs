namespace Ample.Serendipity.Tests;

/// <summary>M9: the checks of the Doctor: what is fine, what is only worth knowing, what is missing, and the report text.</summary>
public sealed class DoctorChecksTests
{
    private static IReadOnlyList<EngineStatus> Engines(bool lame, bool mf, string? ffmpeg) => ExportEngines.Statuses(lame, mf, ffmpeg);

    [Fact]
    public void A_machine_with_everything_is_all_ok()
    {
        IReadOnlyList<DoctorCheck> checks = DoctorChecks.Machine(Engines(true, true, "ffmpeg"), "ffmpeg", true, ["Speakers"]);
        Assert.All(checks, c => Assert.Equal(DoctorState.Ok, c.State));
        Assert.Contains(checks, c => c.Name == "Audio output" && c.Detail.Contains("Speakers"));
    }

    [Fact]
    public void Missing_things_say_what_to_do()
    {
        IReadOnlyList<DoctorCheck> checks = DoctorChecks.Machine(Engines(false, true, null), null, false, []);
        DoctorCheck audio = checks.Single(c => c.Name == "Audio output");
        Assert.Equal(DoctorState.Missing, audio.State);
        DoctorCheck ffmpeg = checks.Single(c => c.Name == "ffmpeg");
        Assert.Equal(DoctorState.Warn, ffmpeg.State);
        Assert.Contains("winget", ffmpeg.Hint);
        DoctorCheck lame = checks.Single(c => c.Name == "MP3 engine: LAME");
        Assert.Equal(DoctorState.Warn, lame.State);   // another engine is there, so it is only worth knowing
        Assert.Contains("libmp3lame", lame.Hint);
        Assert.Equal(DoctorState.Warn, checks.Single(c => c.Name.StartsWith("Codex", StringComparison.Ordinal)).State);
    }

    [Fact]
    public void No_mp3_engine_at_all_is_missing_not_a_warning()
    {
        IReadOnlyList<DoctorCheck> checks = DoctorChecks.Machine(Engines(false, false, null), null, true, ["x"]);
        Assert.All(checks.Where(c => c.Name.StartsWith("MP3 engine", StringComparison.Ordinal)), c => Assert.Equal(DoctorState.Missing, c.State));
    }
}
