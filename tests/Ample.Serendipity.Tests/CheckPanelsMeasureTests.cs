using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>What the Properties panel and the Error List cost the UI thread at a check of a big song, made again and kept. Runs only with AMPLE_PARSE_SONG.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class CheckPanelsMeasureTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Panel_time_at_a_check()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PARSE_SONG") is not { Length: > 0 } song) return;
        string project = Path.Combine(Path.GetTempPath(), "ample-panels-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        string text = await File.ReadAllTextAsync(song);
        List<string> lines = [];
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "big.amplet"), text);
            WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 120_000);
            ErrorListPanel errors = new();
            PropertiesPanel properties = new();
            Grid both = new();
            both.ColumnDefinitions.Add(new ColumnDefinition());
            both.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(properties, 1);
            both.Children.Add(errors);
            both.Children.Add(properties);
            Window win = new() { Width = 1200, Height = 800, Content = both };
            win.Show();
            BlockNode node = doc.Parsed!.Blocks.OrderByDescending(b => b.Parameters.Count).First();
            lines.Add($"{doc.Diagnostics.Count} problems; block {node.Name} ({node.Type}, {node.Parameters.Count} parameters)");
            for (int i = 0; i < 6; i++)
            {
                Stopwatch watch = Stopwatch.StartNew();
                errors.Show(doc.Diagnostics);
                properties.Show(doc.Parsed!.Blocks.First(b => b.Name == node.Name), doc.Spec, doc);
                win.UpdateLayout();
                double made = watch.Elapsed.TotalMilliseconds;

                // a check after an edit of another block: what the panels do now
                doc.AddBlock("tremolo");
                WpfThread.PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 120_000);
                watch.Restart();
                errors.Show(doc.Diagnostics);
                properties.ShowChecked(doc.Parsed!.Blocks.First(b => b.Name == node.Name), doc.Spec, doc);
                win.UpdateLayout();
                lines.Add($"run {i}: made again {made:0.0} ms, after a check of a new block elsewhere {watch.Elapsed.TotalMilliseconds:0.0} ms (builds {properties.Builds})");
            }

            win.Close();
        });
        foreach (string line in lines) output.WriteLine(line);
    }
}
