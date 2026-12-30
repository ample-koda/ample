using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>A panel that the person opened from the View menu is there again at the next start, in every look.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class PanelsAfterRestartTests
{
    [Theory]
    [InlineData(StudioTheme.Metal, "patterns")]
    [InlineData(StudioTheme.Metal, "patterns keyboard midi-monitor")]
    [InlineData(StudioTheme.Dark, "keyboard patterns")]
    public void A_panel_that_was_open_is_open_after_a_restart(string theme, string opened) => WpfThread.Run(() =>
    {
        using InTheme look = new(theme);
        string kept;
        using (MainWindowRig first = new(sourceControl: false, history: false))
        {
            foreach (string id in opened.Split(' '))
            {
                MenuItem item = Items((Menu)first.Window.FindName("MainMenu")).Single(i => i.Tag as string == "panel:" + id);
                item.IsChecked = true;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.True(first.Window.Panel(id)!.IsVisible);
            }

            WpfThread.PumpUntil(() => true, 300);
            first.Window.Close();
            kept = File.ReadAllText(Path.Combine(first.Folder, "settings", "settings.json"));
        }

        using MainWindowRig again = new(sourceControl: false, history: false, start: rig =>
        {
            Directory.CreateDirectory(Path.Combine(rig.Folder, "settings"));
            File.WriteAllText(Path.Combine(rig.Folder, "settings", "settings.json"), kept);
            return null;
        });
        WpfThread.PumpUntil(() => again.Window.OpenDocuments().OfType<SongDocument>().Any(), 300);
        string log = Path.Combine(again.Folder, "settings", "errors.log");
        string said = File.Exists(log) ? File.ReadAllText(log) : "no log";
        // the monitor would open every MIDI device: with MIDI in off it waits until the person asks for it
        foreach (string id in opened.Split(' ').Where(p => p != "midi-monitor"))
        {
            Assert.Contains("ContentId=\\u0022" + id, kept, StringComparison.Ordinal);
            Assert.True(again.Window.Panel(id) is { IsVisible: true, Content: not null }, $"{id}: {again.Window.Panel(id)?.IsVisible}; {said}; {again.Window.SerializeDock()}");
        }
    });

    private static IEnumerable<MenuItem> Items(ItemsControl menu) => menu.Items.OfType<MenuItem>().SelectMany(i => Items(i).Prepend(i));
}
