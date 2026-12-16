using System.Text;

namespace Ample.Language;

public static partial class Parser
{
    private sealed partial class Run
    {
        // blob "sha256:<64 hex>" {  <base64url lines>  }: read as one run of characters, never tokenized (a state can be megabytes)
        partial void ExtraBody(ref int i, string line, ref bool handled)
        {
            if (!PluginBlobs.TryHeader(line.Trim(), out string said)) return;
            handled = true;
            int open = i;
            StringBuilder characters = new();
            int close = open + 1;
            bool tooBig = false;
            for (; close < lines.Length; close++)
            {
                ReadOnlySpan<char> text = lines[close].AsSpan().Trim();
                if (text is "}") break;
                if (text.Length == 0) continue;
                if (!PluginBlobs.IsBody(text))
                {
                    Add(close, "AMP5009", Severity.Error, "A blob holds base64url characters only (A-Z a-z 0-9 - _).", new Opts());
                    close = SkipToClose(close);
                    characters.Clear();
                    break;
                }

                // four characters carry three bytes
                if ((characters.Length + text.Length) / 4 * 3 > PluginBlobs.MaxBytes)
                {
                    tooBig = true;
                    continue;
                }

                characters.Append(text);
            }

            i = Math.Min(close, lines.Length - 1);
            if (close >= lines.Length)
            {
                Add(open, "AMP5009", Severity.Error, "This blob is not closed (missing \"}\").", new Opts());
                return;
            }

            string? hex = PluginBlobs.HexOf(said);
            if (hex is null)
            {
                Add(open, "AMP5009", Severity.Error, "The id of a blob is sha256: and 64 hex characters.", new Opts());
            }
            else if (tooBig)
            {
                Add(open, "AMP5009", Severity.Error, $"This blob is bigger than {PluginBlobs.MaxBytes / 1024 / 1024} MiB.", new Opts());
            }
            else if (characters.Length > 0 && blobs.ContainsKey(hex))
            {
                Add(open, "AMP5009", Severity.Error, "This blob is in the song twice.", new Opts());
            }
            else if (characters.Length > 0 && blobs.Values.Sum(v => (long)v.Length) + characters.Length > PluginBlobs.MaxTotalBytes / 3 * 4)
            {
                Add(open, "AMP5009", Severity.Error, $"The blobs of a song hold {PluginBlobs.MaxTotalBytes / 1024 / 1024} MiB at most together.", new Opts());
            }
            else if (characters.Length > 0)
            {
                blobs[hex] = characters.ToString();
            }
        }

        private int SkipToClose(int at)
        {
            while (at < lines.Length && lines[at].Trim() != "}") at++;
            return at;
        }

        // a block that names a blob (state "sha256:...") gets its characters; the bytes are checked against the id where they are read
        partial void AttachBlobs()
        {
            if (blobs.Count == 0) return;
            foreach (BlockNode block in BlockList)
            {
                Parameter? state = block.Parameters.LastOrDefault(p => p.Name == "state");
                if (state is not null && PluginBlobs.HexOf(state.Value) is { } hex && blobs.TryGetValue(hex, out string? characters)) block.Blob = characters;
            }
        }
    }
}
