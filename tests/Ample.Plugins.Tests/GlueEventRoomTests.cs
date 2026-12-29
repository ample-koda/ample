using System.Runtime.InteropServices;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// The events the glue gives to a plugin (PLA-2, findings E1 to E3): every event of a block has a place, and nothing is written past the end. No plugin runs here.
/// </summary>
public sealed class GlueEventRoomTests
{
    [Fact]
    public unsafe void Every_event_of_a_very_full_block_keeps_its_place_and_its_bytes()
    {
        const int Many = 10_000;   // the old buffer held 4096 and stopped at 4000
        using EventRoom room = new(64);
        for (int i = 0; i < Many; i++)
        {
            byte* at = room.Add();
            Assert.True(new ReadOnlySpan<byte>(at, 64).IndexOfAnyExcept((byte)0) < 0);
            *(int*)at = i;
            *(int*)(at + 60) = ~i;   // the last bytes of the place
        }

        Assert.Equal(Many, room.Count);
        for (int i = 0; i < Many; i++)
        {
            nint at = room.At((uint)i);
            Assert.Equal((i, ~i), (Marshal.ReadInt32(at), Marshal.ReadInt32(at, 60)));
        }

        Assert.Equal((0, 0), (room.At(Many), room.At(uint.MaxValue)));
    }

    [Fact]
    public unsafe void A_new_block_starts_empty_and_its_places_are_zeros_again()
    {
        using EventRoom room = new(8);
        *(long*)room.Add() = -1;
        room.Clear();
        Assert.Equal((0, 0), (room.Count, room.At(0)));
        Assert.Equal(0, *(long*)room.Add());
    }

    [Fact]
    public void A_knob_that_waits_is_one_value_the_last_one()
    {
        WaitingValues values = new();
        for (int i = 0; i < 5000; i++) values.Set("a", i);
        values.Set("b", 1);
        values.Set("a", -1);
        Assert.Equal([("a", -1.0), ("b", 1.0)], values.Take());
        Assert.Empty(values.Take());
        values.Set("b", 2);
        Assert.Equal([("b", 2.0)], values.Take());
    }

    [Fact]
    public void A_knob_that_is_let_go_keeps_its_place()
    {
        string folder = Path.Combine(Ample.Testing.RepoRoot.Folder, "src", "Ample.Plugins.Glue");
        foreach (string name in new[] { "LegacyBackend.cs", "Vst3Backend.cs" })
        {
            string source = File.ReadAllText(Path.Combine(folder, name));
            Assert.Contains("null, \"end\")", source, StringComparison.Ordinal);
            Assert.Contains("null, \"begin\")", source, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\b0(\.0)?, ""(begin|end)""\)", source);   // 0 is a place: the knob fell to it
        }

        Assert.Contains("if (place is { } known) edited[\"value\"] = known;", File.ReadAllText(Path.Combine(folder, "Program.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void No_glue_leaves_events_of_a_block_out()
    {
        foreach (string name in new[] { "ClapBackend.cs", "LegacyBackend.cs", "Vst3Backend.cs" })
        {
            string source = File.ReadAllText(Path.Combine(Ample.Testing.RepoRoot.Folder, "src", "Ample.Plugins.Glue", name));
            int from = source.IndexOf("public void Process(", StringComparison.Ordinal);
            int to = source.IndexOf("ProcessReplacing)(", from, StringComparison.Ordinal);
            string body = to > 0 ? source[from..to] : source[from..Math.Min(source.Length, from + 2500)];
            Assert.DoesNotContain("break;", body, StringComparison.Ordinal);
            Assert.Contains("pending.Take()", body, StringComparison.Ordinal);
        }
    }
}
