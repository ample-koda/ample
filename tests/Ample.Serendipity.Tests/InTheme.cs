using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A theme for one check, on the shared WPF thread. The Studio takes its theme once, at the start, and goes from the dark colours to another theme, never back. This keeps every resource
/// as it was and puts it back at the end, so the next check has the dark colours again.
/// </summary>
internal sealed class InTheme : IDisposable
{
    private readonly List<(ResourceDictionary Of, Dictionary<object, object> Was)> kept = [];

    /// <summary>Initializes a new instance of the <see cref="InTheme"/> class: the theme is applied.</summary>
    /// <param name="theme">The theme.</param>
    public InTheme(string theme)
    {
        ResourceDictionary all = Application.Current.Resources;
        Assert.True(Chrome(StudioTheme.Dark) == Chrome(all), "an earlier check left the colours of another theme");
        Keep(all);
        StudioTheme.Apply(all, theme);
        if (Chrome(theme) == Chrome(all)) return;
        Color got = Chrome(all);
        Dispose();   // the next check has the dark colours again
        Assert.Fail($"The theme {theme} has the chrome {got}, not {Chrome(theme)}.");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach ((ResourceDictionary of, Dictionary<object, object> was) in kept)
        {
            foreach (object key in of.Keys.Cast<object>().Where(k => !was.ContainsKey(k)).ToList()) of.Remove(key);
            foreach ((object key, object value) in was) if (!ReferenceEquals(of[key], value)) of[key] = value;
        }

        StudioTheme.Apply(Application.Current.Resources, StudioTheme.Dark);
    }

    private static Color Chrome(string theme) => StudioTheme.Map(Color.FromRgb(0x2D, 0x2D, 0x30), theme);

    private static Color Chrome(ResourceDictionary all) => ((SolidColorBrush)all["Chrome"]).Color;

    private void Keep(ResourceDictionary one)
    {
        kept.Add((one, one.Keys.Cast<object>().ToDictionary(k => k, k => one[k])));
        foreach (ResourceDictionary merged in one.MergedDictionaries) Keep(merged);
    }
}
