using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Hum;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The audio routes (#2544, step 32): finding the melody in a hum and saving it as a MIDI file. Routes.Declare keeps their registrations (the catalogue
/// and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class AudioApi
{
    /// <summary>The route /api/hum/transcribe. (POST /api/hum/transcribe)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> HumTranscribe(ProjectSession s, HttpContext c)
    {
        byte[] wav = await ReadBodyAsync(c, 40_000_000);
        return Ok(HumTranscriber.ToJson(HumTranscriber.Transcribe(wav, HumOptionsOf(c))));
    }

    /// <summary>The route /api/hum/save-midi. (POST /api/hum/save-midi)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> HumSaveMidi(ProjectSession s, HttpContext c, EventBus events)
    {
        JsonElement body = await Body(c);
        string folder = (Opt(body, "folder") ?? string.Empty).Trim('/');
        string stem = new([.. (Opt(body, "name") ?? "hum").Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-')]);
        if (stem.Length == 0) stem = "hum";
        double tempo = body.TryGetProperty("tempo", out JsonElement t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : 120;
        byte[] bytes = HumMidi.Build(body.GetProperty("notes").EnumerateArray(), tempo);
        string path = string.Empty;
        for (int n = 1; n < 1000; n++)
        {
            path = (folder.Length > 0 ? folder + "/" : string.Empty) + (n == 1 ? stem : stem + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ".mid";
            if (!s.Fs.FileExists(ProjectPath.Resolve(s.Fs, s.Root, path))) break;
        }

        if (ProjectPath.IsPrivate(path, anyDepth: true) || HasProjectLink(s.Fs, s.Root, path))
        {
            throw new AmpleException("AMP5285", "Nothing can be created in the private project folder or through a link.");
        }
        if (folder.Length > 0 && !s.Fs.DirectoryExists(ProjectPath.Resolve(s.Fs, s.Root, folder))) await s.Bus.ExecuteAsync(new CreateFolderCommand(folder), c.RequestAborted).ConfigureAwait(false);
        await s.Bus.ExecuteAsync(new ImportFileCommand(path, bytes), c.RequestAborted).ConfigureAwait(false);
        events.Publish("files.changed", new { paths = new[] { path } });
        return Ok(new { path, notes = body.GetProperty("notes").GetArrayLength() });
    }
}
