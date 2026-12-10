using System.Windows;

namespace Ample.Serendipity;

/// <summary>S2: the llamas of a song get the place of their block (for the rope) and the place the person left them.</summary>
public sealed partial class MainWindow
{
    private void WireLlamas(SongDocument doc)
    {
        doc.WireLlamaBlocks();
        WireAvatars(doc);
        LlamaArt.PreferStanding = settings.LlamaStanding;
        doc.Llamas.KeepPose = up =>
        {
            settings.LlamaStanding = up;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        string Key(string block) => doc.Path + "|" + block;
        doc.Llamas.SavedPlace = block => settings.LlamaPlaces.TryGetValue(Key(block), out double[]? xy) ? new Point(xy[0], xy[1]) : null;
        doc.Llamas.KeepPlace = (block, at) =>
        {
            if (settings.LlamaPlaces.Count >= StudioSettings.MaxLlamaPlaces && !settings.LlamaPlaces.ContainsKey(Key(block))) settings.LlamaPlaces.Clear();
            settings.LlamaPlaces[Key(block)] = [at.X, at.Y];
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
    }

    // the avatars that plugin blocks bring; a build without plugins has none
    partial void WireAvatars(SongDocument doc);
}
