using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Plugins.Package;

/// <summary>Builds the song of a Derived package once from its own files, before it is written, and says when it does not sound as the song it was made from.</summary>
internal static class TxDerivedCheck
{
    /// <summary>Adds a warning to the export when the Derived song sounds different, or when that could not be found out.</summary>
    /// <param name="s">The project.</param>
    /// <param name="p">The export, with its files.</param>
    /// <param name="ct">Stops it.</param>
    /// <returns>The task.</returns>
    public static async Task AddAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        if (p.MasterDataId is null) return;
        try
        {
            if (await DifferenceAsync(s, p, ct).ConfigureAwait(false) is { } said) p.Warnings.Add(said);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            p.Warnings.Add("Whether the Derived song sounds as the song could not be checked: " + ex.Message);
        }
    }

    private static async Task<string?> DifferenceAsync(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        string stage = Path.Combine(p.TempFolder, "check-project");
        using (await ProjectStore.CreateAsync(s.Fs, s.Clock, new GuidV7Generator(), stage, "check", null, ct).ConfigureAwait(false)) { }
        try
        {
            // a file of a pack or of another folder is found where the song finds it now; the others lie where the package has them
            foreach (TxAsset a in p.Assets.Where(a => a.Kind is "project" or "library" && a.SubsetFile is null)) Copy(a.FullPath, a.EntryPath);
            foreach (TxAsset a in p.Assets.Where(a => a.Kind is "project" && a.SubsetFile is not null)) Copy(a.SubsetFile!, a.EntryPath);
            foreach (TxDerivedAsset a in p.DerivedAssets) Copy(a.TempFile, a.File);
            Takebank bank = Takebank.Open(s.Fs, s.Clock, stage);
            BuildEngine engine = new(bank, s.Spec, s.Manifest.Id, stage, s.AmpleRoot);
            // the copy has no settings of its own: it is read with the capabilities and limits of the project, as the song was
            ProjectLayers? rules = s.Modules().ParseExpanded(p.SongText, s.Spec, ct).ProjectLayers;
            using ModuleService modules = ModuleService.ForImportedSong(stage, rules);
            BuildReport report = await engine.BuildAsync(
                modules.ParseExpanded(p.SongText, s.Spec, ct), new BuildOptions("bake", null, null, 0, p.Renderers, null, null, null, null), ct).ConfigureAwait(false);
            string? data = report.MasterTakeId is null ? null : TxExport.AudioData(bank, report.MasterTakeId, null);
            if (data is null)
            {
                string[] failed = [.. report.Blocks.Where(b => b.Status is "failed" or "skipped").Take(3).Select(b => $"{b.Block}: {b.Message}")];
                return "The Derived song did not build when it was tried: " + string.Join("; ", failed);
            }

            if (data == p.MasterDataId) return null;
            using Stream original = s.Bank.OpenData(p.MasterDataId!), derived = bank.OpenData(data);
            return Compare(Samples(original), Samples(derived));
        }
        finally
        {
            s.Fs.DeleteDirectory(stage, recursive: true);
        }

        void Copy(string from, string place)
        {
            string to = Path.Combine(stage, place.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
        }
    }

    private static (float[] Left, float[] Right, int Rate) Samples(Stream wav)
    {
        using MemoryStream held = new();
        wav.CopyTo(held);
        byte[] bytes = held.ToArray();
        if (FloatTake.Is(bytes))
        {
            (float[] left, float[] right, bool stereo, int floatRate) = FloatTake.Decode(bytes);
            return (left, stereo ? right : left, floatRate);
        }

        (StereoBuffer buffer, int rate) = ChannelAudio.Decode(bytes);
        return ([.. buffer.Left.Select(v => v / 32768f)], [.. buffer.Right.Select(v => v / 32768f)], rate);
    }

    /// <summary>What to say about two sounds.</summary>
    /// <param name="a">The sound of the song.</param>
    /// <param name="b">The sound of the Derived song.</param>
    /// <returns>A sentence, or null when they are the same (a longer one that ends in silence is the same).</returns>
    internal static string? Compare((float[] Left, float[] Right, int Rate) a, (float[] Left, float[] Right, int Rate) b)
    {
        if (a.Rate != b.Rate)
        {
            return FormattableString.Invariant(
                $"The Derived song does not sound as the song: it has {b.Rate} samples per second and the song {a.Rate}. Listen to it before you share it.");
        }

        if (new[] { a.Left, a.Right, b.Left, b.Right }.Any(side => side.Any(v => !float.IsFinite(v))))
        {
            return "Whether the Derived song sounds as the song could not be checked: a sample of one of them is not a number. Listen to both before you share it.";
        }

        float most = 0;
        int first = -1;
        static float At(float[] x, int i) => i < x.Length ? x[i] : 0;
        for (int i = 0; i < Math.Max(a.Left.Length, b.Left.Length); i++)
        {
            float off = Math.Max(Math.Abs(At(a.Left, i) - At(b.Left, i)), Math.Abs(At(a.Right, i) - At(b.Right, i)));
            if (off > 0 && first < 0) first = i;
            most = Math.Max(most, off);
        }

        if (first < 0) return null;
        // sample-math-ok: only the number in a message
        double decibels = 20 * Math.Log10(most);
        return FormattableString.Invariant(
            $"The Derived song does not sound exactly as the song: the largest difference is {decibels:0.0} dB, the first is after {first / (double)a.Rate:0.00} s. Listen to it before you share it.");
    }
}
