using System.Reflection;

namespace Ample.Language.Tests;

/// <summary>Every place that makes a changed block starts from <see cref="BlockNode.CopyHeader()"/>, so a property added later is copied everywhere or this test fails.</summary>
public sealed class BlockCopyTests
{
    [Fact]
    public void The_header_copy_keeps_every_property_that_is_not_a_list()
    {
        BlockNode block = new()
        {
            AutoBars = 18,
            AmpleVersion = 2,
            AsWritten = new() { Type = "synth", Name = "lead" },
            Type = "synth",
            Name = "lead",
            RawName = "\"lead\"",
            Class = "pinned",
            Version = "1.0",
            Freeze = "f",
            Blob = "AAAA",
            NotesFormula = "scale-of c",
            NoteContext = () => new NotePipeline.Context(),
            Line = 4,
            CloseLine = 9,
            Skipped = true,
            ContentBars = 3,
            Sections = [new SectionNode { Kind = "voice" }]
        };
        BlockNode copy = block.CopyHeader();
        foreach (PropertyInfo p in typeof(BlockNode).GetProperties().Where(p => p.CanWrite))
        {
            object? value = p.GetValue(block);
            Assert.False(Equals(value, p.GetValue(new BlockNode())), $"the test gives {p.Name} no value of its own");
            Assert.Equal(value, p.GetValue(copy));
        }
    }

    [Fact]
    public void A_block_without_a_length_keeps_the_length_of_its_music_through_a_parameter_copy()
    {
        const string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi score {\n  file scores/a.mid\n  bars 18\n}\n\n"
            + "midi-render sound {\n  from score.sequence -> sequence\n}\n";
        BlockNode sound = Parser.Parse(song, Corpus.Spec).Blocks.Single(b => b.Name == "sound");
        Assert.Equal(18, sound.CopyHeader().AutoBars);
    }
}
