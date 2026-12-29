namespace Ample.Serendipity.Tests;

/// <summary>The setting for the number of background build threads of Pulse (Settings, Audio and playback).</summary>
public sealed class BackgroundThreadsSettingTests
{
    [Fact]
    public void Zero_is_automatic_a_quarter_of_the_cores_and_never_below_one()
    {
        PlaybackSettings settings = new();
        Assert.Equal(0, settings.BackgroundBuildThreads);
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 4), settings.EffectiveBackgroundThreads());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public void A_number_is_used_but_held_between_one_and_the_cores(int asked, int expected)
    {
        PlaybackSettings settings = new() { BackgroundBuildThreads = asked };
        Assert.Equal(Math.Min(expected, PlaybackSettings.MaxBackgroundThreads), settings.EffectiveBackgroundThreads());
        settings.BackgroundBuildThreads = 10_000;
        Assert.Equal(PlaybackSettings.MaxBackgroundThreads, settings.EffectiveBackgroundThreads());
        settings.Normalize();
        Assert.Equal(PlaybackSettings.MaxBackgroundThreads, settings.BackgroundBuildThreads);
    }

    [Fact]
    public void The_setting_is_in_the_catalogue_and_survives_a_save()
    {
        SettingItem entry = SettingsCatalog.Items.Single(d => d.Title == "Background build threads");
        Assert.Equal(SettingsCatalog.Advanced, entry.Category);
        StudioSettings settings = new();
        entry.Set(settings, 2.0);
        string json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.Equal(Math.Min(2, PlaybackSettings.MaxBackgroundThreads), System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(json)!.Playback.BackgroundBuildThreads);
    }

    [Fact]
    public void A_negative_number_means_automatic_too()
    {
        PlaybackSettings settings = new() { BackgroundBuildThreads = -5 };
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 4), settings.EffectiveBackgroundThreads());
        settings.Normalize();
        Assert.Equal(0, settings.BackgroundBuildThreads);
    }
}

/// <summary>The setting for the memory of the scratch pool of the engine (Settings, Audio and playback).</summary>
public sealed class BackgroundBuildMemorySettingTests
{
    [Fact]
    public void The_default_is_512_mb_zero_turns_the_pool_off_and_the_number_is_held_in_range()
    {
        PlaybackSettings settings = new();
        Assert.Equal(512, settings.BackgroundBuildMemoryMb);
        settings.BackgroundBuildMemoryMb = -3;
        settings.Normalize();
        Assert.Equal(0, settings.BackgroundBuildMemoryMb);
        settings.BackgroundBuildMemoryMb = 1_000_000;
        settings.Normalize();
        Assert.Equal(16_384, settings.BackgroundBuildMemoryMb);
    }

    [Fact]
    public void The_setting_is_in_the_catalogue_and_survives_a_save()
    {
        SettingItem entry = SettingsCatalog.Items.Single(d => d.Title == "Background build memory (MB)");
        StudioSettings settings = new();
        entry.Set(settings, 256.0);
        string json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.Equal(256, System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(json)!.Playback.BackgroundBuildMemoryMb);
    }
}
