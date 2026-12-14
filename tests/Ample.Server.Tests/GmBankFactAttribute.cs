namespace Ample.Server.Tests;

/// <summary>Where the shared General MIDI bank (MuseScore General) must be installed for a test that plays it, and the skip reason when it is not (#2523).</summary>
public static class GmBank
{
    /// <summary>Gets the folder of the bank in the library of this machine.</summary>
    public static string Folder => Path.Combine(Ample.Storage.Library.Library.DefaultHome(), "audio-packs", "licensed", "musescore-general");

    /// <summary>Gets the skip reason, or null when the bank is installed.</summary>
    public static string? Missing => Directory.Exists(Folder)
        ? null
        : "needs the General MIDI bank in the library of this machine (node tools/fetch-gm-soundfont.mjs --download --into)";
}

/// <summary>A test that plays the shared General MIDI bank: Skipped with the reason where the bank is not installed, never passed without running.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class GmBankFactAttribute : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? GmBank.Missing; set => base.Skip = value; }
}

/// <summary>A theory that plays the shared General MIDI bank: Skipped with the reason where the bank is not installed.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class GmBankTheoryAttribute : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? GmBank.Missing; set => base.Skip = value; }
}
