using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The tips of the sets of AMPLE's audio packs: carried by the catalog the program embeds (audio-packs/packs-index.json), never by a set.json.</summary>
public sealed class PackCatalogTests
{
    [Fact]
    public void The_embedded_catalog_has_a_tip_for_every_installed_free_set_and_the_rusty_alias_finds_its_set()
    {
        string[] sets =
        [
            "big-rusty-drums/kit", "frankensnare/snare", "swirly-drums/kit", "unruly-drums/kit", "virtuosity-drums/jazz-kit",
            "virtuosity-drums/studio-kit", "the-hat-with-the-phat/hihat", "black-and-blue-basses/babyblue", "black-and-blue-basses/darkblack",
            "black-and-green-guitars/green-electric", "emilyguitar/emily", "growlybass/sustain", "meatbass/pizzicato", "meatbass/pizzicato-deep",
            "shinyguitar/electric", "osiris-piano/upright", "vsco-2-ce/upright-piano", "vsco-2-ce/violin-pizzicato",
        ];
        foreach (string set in sets)
        {
            string? tip = PackCatalog.TipOf("pack:free/" + set);
            Assert.False(string.IsNullOrEmpty(tip), set);
        }

        Assert.Equal(PackCatalog.TipOf("pack:free/big-rusty-drums/kit"), PackCatalog.TipOf(DrumKits.Rusty));
        Assert.Contains("frankensnare/snare", PackCatalog.TipOf("pack:free/frankensnare/snare"), StringComparison.Ordinal);
        Assert.Null(PackCatalog.TipOf("samples/drums"));
        Assert.Null(PackCatalog.TipOf("pack:free/unruly-drums"));
    }

    [Fact]
    public void A_catalog_keeps_valid_tips_and_leaves_out_the_rest()
    {
        string json = """
            [
              { "id": "a-pack", "tier": "free", "tips": { "kit": "Use it.", "../x": "bad name", "empty": "", "number": 3 } },
              { "id": "b-pack", "tier": "weird", "tips": { "kit": "wrong tier" } },
              { "id": "c-pack", "tier": "licensed", "tips": { "grand": "Credit the author." } },
              { "id": "d-pack", "tier": "free" }
            ]
            """;
        IReadOnlyList<PackSetTip> tips = PackCatalog.TipsOf(json);
        Assert.Equal(["pack:free/a-pack/kit", "pack:licensed/c-pack/grand"], tips.Select(t => t.Value));
        Assert.Equal("Use it.", PackCatalog.TipOf("pack:free/a-pack/kit/", tips));
        Assert.Empty(PackCatalog.TipsOf(string.Empty));
    }
}
