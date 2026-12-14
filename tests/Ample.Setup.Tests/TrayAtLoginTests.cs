using System.Collections.Generic;
using System.Text.Json;
using Ample.Hub.Core;

namespace Ample.Setup.Tests;

/// <summary>The Tune-up switch "start the tray when I sign in": the Run value (the rule the hub uses) and startAtLogin in hub.json must agree.</summary>
public class TrayAtLoginTests
{
    private sealed class FakeStore : IRunEntryStore
    {
        public string? Value;
        public string? Read() => Value;
        public void Write(string value) => Value = value;
        public void Delete() => Value = null;
    }

    private static Dictionary<string, object> Parse(string text) => JsonSerializer.Deserialize<Dictionary<string, object>>(text)!;

    private static string Serialize(Dictionary<string, object> settings) => JsonSerializer.Serialize(settings);

    private static JsonElement Switch(string? existing, bool on)
        => JsonDocument.Parse(HubSettingsMerge.Merge(existing!, null, Parse, Serialize, true, on)).RootElement.Clone();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_switch_writes_startAtLogin_and_keeps_the_sign_in_and_the_other_fields(bool on)
    {
        JsonElement root = Switch("{\"mainPort\":4242,\"mainLogin\":true,\"future\":\"x\",\"startAtLogin\":" + (!on).ToString().ToLowerInvariant() + "}", on);
        Assert.Equal(on, root.GetProperty("startAtLogin").GetBoolean());
        Assert.True(root.GetProperty("mainLogin").GetBoolean());
        Assert.Equal(4242, root.GetProperty("mainPort").GetInt32());
        Assert.Equal("x", root.GetProperty("future").GetString());
    }

    [Fact]
    public void The_switch_makes_a_missing_file_with_sign_in_off()
    {
        JsonElement root = Switch(null, true);
        Assert.True(root.GetProperty("startAtLogin").GetBoolean());
        Assert.False(root.GetProperty("mainLogin").GetBoolean());
    }

    [Fact]
    public void Switching_on_writes_the_quoted_hub_path_and_switching_off_removes_it_like_the_hub_does()
    {
        FakeStore store = new();
        Assert.Null(RunEntryPolicy.Apply(store, true, @"D:\Apps\AMPLE\hub\Ample.Hub.exe"));
        Assert.Equal("\"D:\\Apps\\AMPLE\\hub\\Ample.Hub.exe\"", store.Value);
        Assert.Null(RunEntryPolicy.Apply(store, false, null));
        Assert.Null(store.Value);
        Assert.Null(RunEntryPolicy.Apply(store, false, null));   // off twice: no error
    }

    [Fact]
    public void Without_a_hub_path_the_switch_says_why_it_changed_nothing()
    {
        FakeStore store = new();
        Assert.NotNull(RunEntryPolicy.Apply(store, true, ""));
        Assert.Null(store.Value);
    }
}
