using System.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Storage.BlackBox;

namespace Ample.Serendipity;

/// <summary>Bringing a song from another program in: the files go into the project through its journal, the song is written last, and a failure takes the files away again.</summary>
public sealed partial class StudioSession
{
    /// <summary>Copies the files and writes the song.</summary>
    /// <param name="name">The name of the song, without its extension.</param>
    /// <param name="wish">What the person chose.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The project path of the song and what was made.</returns>
    /// <exception cref="AmpleException">The song could not be made; nothing stays in the project.</exception>
    public async Task<(string Path, MigrationResult Result)> MakeMigratedAsync(string name, MigrationWish wish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wish);
        RefuseRemote();
        string song = name + ".amplet", folder = "assets";
        string songFull = ProjectPathRules.Resolve(ProjectRoot, song);
        if (File.Exists(songFull)) throw new AmpleException("AMP5243", song + " exists already.");
        string stem = new([.. name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);
        folder = ProjectPathRules.Child(folder, stem);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        string Target(string source)
        {
            string wanted = new([.. Path.GetFileNameWithoutExtension(source).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')]);
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (wanted.Trim('-').Length == 0) wanted = "track";
            for (int i = 1; ; i++)
            {
                string relative = ProjectPathRules.Child(folder, (i == 1 ? wanted : wanted + "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)) + extension);
                if (!File.Exists(ProjectPathRules.Resolve(ProjectRoot, relative)) && taken.Add(relative)) return relative;
            }
        }

        string? midiPath = wish.MidiPath is null ? null : Target(wish.MidiPath);
        List<(string From, string To)> copies = [];
        if (midiPath is not null) copies.Add((wish.MidiPath!, midiPath));
        List<MigrationAudio> audio = [];
        foreach ((string from, double seconds) in wish.Audio)
        {
            string to = Target(from);
            copies.Add((from, to));
            audio.Add(new MigrationAudio(Path.GetFileNameWithoutExtension(from), to, seconds));
        }

        // the song is worked out before anything is copied: a song that cannot be made leaves nothing behind
        MigrationResult made = SongMigration.Make(name, 1, wish.Midi, midiPath, wish.Choices, audio, Parse, Spec);
        if (made.Song is null) throw new AmpleException("AMP5285", made.Problem ?? "The song could not be made.");
        List<string> copied = [];
        try
        {
            await RunCommandsAsync(
                async bus =>
                {
                    foreach ((string from, string to) in copies)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await bus.ExecuteAsync(new ImportFileCommand(to, await File.ReadAllBytesAsync(from, cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
                        copied.Add(to);
                    }

                    await bus.ExecuteAsync(new WriteFileCommand(song, made.Song), cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (copied.Count > 0) await DeleteAsync(copied, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        RecordProject("Brought in " + song);
        return (song, made);
    }
}
