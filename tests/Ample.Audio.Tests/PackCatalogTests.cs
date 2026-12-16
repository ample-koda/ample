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
            "shinyguitar/electric", "osiris-piano/upright", "vsco-2-ce/upright-piano", "vsco-2-ce/violin-pizzicato", "tr-808/kit", "tr-808/bass",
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
    public void Every_pack_of_the_embedded_catalog_has_a_valid_licence_kind_that_fits_its_tier()
    {
        using System.Text.Json.JsonDocument catalog = System.Text.Json.JsonDocument.Parse(PackCatalog.IndexJson);
        int packs = 0;
        foreach (System.Text.Json.JsonElement pack in catalog.RootElement.EnumerateArray())
        {
            string id = pack.GetProperty("id").GetString()!, tier = pack.GetProperty("tier").GetString()!;
            string kind = pack.GetProperty("licenseKind").GetString()!;
            Assert.Contains(kind, PackCatalog.LicenseKinds);
            Assert.Equal(tier == "licensed", kind == "credit");
            if (kind == "cc0") Assert.Contains("CC0", pack.GetProperty("license").GetString()!, StringComparison.Ordinal);
            Assert.Equal(PackCatalog.LicenseLabel(kind), PackCatalog.LicenseLabel(PackCatalog.LicenseKindOf(kind, tier)));
            packs++;
        }

        Assert.True(packs >= 18);
        Assert.Equal("CC0", PackCatalog.LicenseLabel("cc0"));
        Assert.Equal("Free to use", PackCatalog.LicenseLabel("free"));
        Assert.Equal("Credit needed", PackCatalog.LicenseLabel("credit"));
        Assert.Equal("Free to use", PackCatalog.LicenseLabel("nonsense"));
        Assert.Equal("credit", PackCatalog.LicenseKindOf(null, "licensed"));
        Assert.Equal("free", PackCatalog.LicenseKindOf("bad", "free"));
    }

    [Fact]
    public void The_tr_808_pack_is_free_to_use_with_its_own_tips()
    {
        Assert.False(string.IsNullOrEmpty(PackCatalog.TipOf("pack:free/tr-808/kit")));
        Assert.False(string.IsNullOrEmpty(PackCatalog.TipOf("pack:free/tr-808/bass")));
        using System.Text.Json.JsonDocument catalog = System.Text.Json.JsonDocument.Parse(PackCatalog.IndexJson);
        System.Text.Json.JsonElement pack = catalog.RootElement.EnumerateArray().First(p => p.GetProperty("id").GetString() == "tr-808");
        Assert.Equal("free", pack.GetProperty("licenseKind").GetString());
        Assert.Contains("ABSOLUTELY FREE!", pack.GetProperty("license").GetString()!, StringComparison.Ordinal);
        Assert.Contains("check the terms yourself", pack.GetProperty("license").GetString()!, StringComparison.Ordinal);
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
