using Ample.Tracker;

namespace Ample.Server;

/// <summary>A file of a proposal that is no text and that the project does not have yet, as the review shows it (finding 229).</summary>
/// <param name="Path">The path in the project.</param>
/// <param name="Kind">sound, notes, score or picture; empty when Accept leaves the file out.</param>
/// <param name="Bytes">How large it is.</param>
/// <param name="Sha256">Its content: Accept writes only what was shown.</param>
/// <param name="Taken">The project has a file with this name and another content, so it cannot be accepted.</param>
internal sealed record StagedFile(string Path, string Kind, long Bytes, string Sha256, bool Taken = false)
{
    /// <summary>
    /// What a file is when Accept may write it, else an empty text. The types are the ones the tools of the assistant make or copy (<c>ample_sample_set_add</c>, a tracker import,
    /// <c>ample_copy_file</c>) and the other sounds a song can play. The name alone is not believed, and nothing goes into a folder or file whose name begins with a dot.
    /// </summary>
    internal static string KindOf(string rel, ReadOnlySpan<byte> head)
    {
        if (rel.Split('/').Any(part => part.StartsWith('.'))) return string.Empty;
        return System.IO.Path.GetExtension(rel).ToLowerInvariant() switch
        {
            ".wav" when Is(head, 0, "RIFF") && Is(head, 8, "WAVE") => "sound",
            ".mp3" when Is(head, 0, "ID3") || (head.Length > 2 && head[0] == 0xFF && (head[1] & 0xE6) == 0xE2) => "sound",
            ".flac" when Is(head, 0, "fLaC") => "sound",
            ".ogg" or ".opus" when Is(head, 0, "OggS") => "sound",
            ".aif" or ".aiff" when Is(head, 0, "FORM") && (Is(head, 8, "AIFF") || Is(head, 8, "AIFC")) => "sound",
            ".m4a" when Is(head, 4, "ftyp") => "sound",
            ".sf2" or ".sf3" when Is(head, 0, "RIFF") && Is(head, 8, "sfbk") => "sound",
            ".mid" or ".midi" when Is(head, 0, "MThd") => "notes",
            ".mod" or ".s3m" or ".xm" or ".it" or ".mptm" or ".nst" or ".m15" or ".stk" or ".wow"
                when TrackerFormats.Sniff(head) is not null => "notes",
            ".pdf" when Is(head, 0, "%PDF-") => "score",
            ".mxl" when Is(head, 0, "PK\u0003\u0004") => "score",
            ".png" when head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) => "picture",
            ".jpg" or ".jpeg" when head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) => "picture",
            ".gif" when Is(head, 0, "GIF87a") || Is(head, 0, "GIF89a") => "picture",
            ".webp" when Is(head, 0, "RIFF") && Is(head, 8, "WEBP") => "picture",
            _ => string.Empty,
        };
    }

    private static bool Is(ReadOnlySpan<byte> head, int at, string mark)
    {
        if (head.Length < at + mark.Length) return false;
        for (int i = 0; i < mark.Length; i++)
        {
            if (head[at + i] != mark[i]) return false;
        }

        return true;
    }
}
