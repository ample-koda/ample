namespace Ample.Language.Tests;

/// <summary>What a migration asks of a clip is read once per song (a song of thousands of blocks asks it for each of them), and never handed to a question that differs.</summary>
public sealed class SongFactsTests
{
    private static BlockNode Clip(string name, string notes)
    {
        BlockNode clip = new() { Type = "midi-clip", Name = name };
        clip.Parameters.Add(new Parameter("notes", notes, 0));
        return clip;
    }

    private static BlockNode Player(string from)
    {
        BlockNode player = new() { Type = "sampler", Name = "player-" + from };
        player.Froms.Add(new FromLine(from, "notes", "notes", 0, from, "notes", "notes"));
        return player;
    }

    [Fact]
    public void Each_clip_has_its_own_answer_also_when_it_is_asked_again()
    {
        SongFacts facts = new(4.0, [Clip("inside", "1:0:4:60:100"), Clip("over", "1:3:2:60:100")]);
        for (int i = 0; i < 2; i++)
        {
            Assert.False(facts.MayTie(Player("inside")));
            Assert.True(facts.MayTie(Player("over")));
        }
    }

    [Fact]
    public void A_note_from_the_first_beat_is_a_tie_but_not_one_that_starts_off_the_beat()
    {
        SongFacts facts = new(4.0, [Clip("long", "1:0:6:60:100")]);
        Assert.True(facts.MayTie(Player("long")));
        Assert.False(facts.MayTieOffBeat(Player("long")));
        Assert.True(facts.MayTie(Player("long")));
    }

    [Fact]
    public void A_copy_of_the_facts_in_another_meter_reads_the_clip_again()
    {
        SongFacts four = new(4.0, [Clip("bar", "1:0:4:60:100")]);
        Assert.False(four.MayTie(Player("bar")));
        SongFacts three = four with { BeatsPerBar = 3.0 };
        Assert.True(three.MayTie(Player("bar")));
        Assert.False(four.MayTie(Player("bar")));
    }
}
