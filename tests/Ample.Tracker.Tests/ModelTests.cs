using System.Globalization;
using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>Profiles, defaults, fingerprint, limits and the comparison of two modules.</summary>
public class ModelTests
{
    private static TrackerModule Small() => new()
    {
        Title = "Small",
        Channels = [new TrackerChannel("one"), new TrackerChannel("two")],
        Patterns = [new TrackerPattern(2, 2, [new TrackerCell(61, 1, VolumeCommand.None, 0, TrackerEffect.None, 0), default, default, default])],
        Sequences = [new TrackerSequence("", [0], 0, 1250000, 6)],
        Samples = [new TrackerSample { Name = "tone", Frames = 2, Data = new short[] { 1, -1 }, Sha256 = Hashing.OfSamples([1, -1]) }],
    };

    [Fact]
    public void Every_profile_has_the_behaviours_of_its_program()
    {
        foreach (JsonElement p in Corpus.Json("profiles.json").List("profiles"))
        {
            TrackerProfile profile = Profiles.Of(p.Str("name"))!;
            byte[] bits = Profiles.StoredBits(profile.Quirks);
            Assert.Equal((p.Str("name"), p.Str("bits")), (p.Str("name"), Convert.ToHexStringLower(bits)));
            Assert.Equal(p.Int("count"), profile.Quirks.Bits.Take(Quirk.Stored).Count(b => b != 0));
            for (int q = 0; q < Quirk.Stored; q++) Assert.Equal(profile.Quirks.Has(q), Profiles.FromBits(bits).Has(q));
        }

        Assert.Null(Profiles.Of("protraker"));
        Assert.All(Profiles.Names, n => Assert.Equal(n, Profiles.Of(n)!.Name));
        foreach (TrackerFormat f in Enum.GetValues<TrackerFormat>()) Assert.Equal(f, Profiles.FormatOf(Profiles.DefaultName(f)));
    }

    [Fact]
    [Trait("Matrix", "KM-01")]
    public void The_fingerprint_does_not_follow_the_file_name_or_the_language_of_the_computer()
    {
        TrackerModule a = Small();
        TrackerModule b = a with { Provenance = new TrackerProvenance("other.it", "x", 3, "", false), Original = new byte[] { 1, 2, 3 } };
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal(b.ContentHash, Small().ContentHash);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        Assert.Equal(a.ContentHash, b.ContentHash);
        Assert.NotEqual(a.ContentHash, (a with { Title = "small" }).ContentHash);
        Assert.NotEqual(a.ContentHash, (a with { Samples = [a.Samples[0] with { Sha256 = Hashing.OfSamples([1, 0]) }] }).ContentHash);
    }

    [Fact]
    public void A_comparison_names_the_place_of_what_differs()
    {
        TrackerModule a = Small();
        Assert.Empty(TrackerModule.Difference(a, Small()));
        TrackerPattern p = a.Patterns[0];
        TrackerModule b = a with { Patterns = [p with { Cells = p.Cells.SetItem(3, new TrackerCell(0, 0, VolumeCommand.Volume, 9, TrackerEffect.None, 0)) }] };
        (TrackerPlace place, string what) = Assert.Single(TrackerModule.Difference(a, b));
        Assert.Equal((0, 1, 2, "cell"), (place.Pattern, place.Row, place.Channel, what));
        TrackerModule c = a with { Samples = [a.Samples[0] with { Volume = 3 }], Profile = a.Profile with { OldEffects = true } };
        Assert.Equal(["old effects", "sample 1: volume"], TrackerModule.Difference(a, c).Select(d => d.What));
    }

    [Fact]
    public void Counts_and_limits()
    {
        TrackerSummary s = Small().Summary;
        Assert.Equal((2, 1, 1, 1, 1, 4L, 2L), (s.Channels, s.Patterns, s.Sequences, s.Orders, s.Samples, s.Cells, s.SampleBytes));
        Assert.Null(ModelLimits.Over(4000, 100, 128, 3999, 255, 1000, 1000, TrackerLimits.Default));
        Assert.Contains("4001 patterns", ModelLimits.Over(4001, 0, 0, 0, 0, 0, 0, TrackerLimits.Default), StringComparison.Ordinal);
        Assert.NotNull(ModelLimits.Over(1, 1, 1, 1, 1, 1L << 40, 1, TrackerLimits.Default));
        Assert.Equal(("F0F000z", "F0F00178", "", 128),
            (TrackerModule.DefaultMacros.Parametered[0], TrackerModule.DefaultMacros.Fixed[15], TrackerModule.DefaultMacros.Fixed[16], TrackerModule.DefaultMacros.Fixed.Length));
    }

    [Fact]
    public void A_list_of_issues_ends_and_still_counts_the_errors()
    {
        IssueList list = new(3);
        for (int i = 0; i < 9; i++) list.Error("AMP7003", $"wrong {i}", TrackerPlace.None);
        Assert.Equal((3, 9), (list.Items.Count, list.Errors));
        Assert.EndsWith("the list ends here)", list.Items[2].Message, StringComparison.Ordinal);
    }
}
