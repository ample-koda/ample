namespace Ample.Plugins.Standard;

/// <summary>
/// The first characters a plugin wrote to its error stream. It is read on a thread of its own: on the shared pool a busy program got the text after it had given up on it,
/// and the message about a plugin that stopped then left out why.
/// </summary>
internal sealed class PluginErrorText
{
    private const int Most = 2000;

    private readonly System.Text.StringBuilder kept = new();
    private readonly Thread reader;

    /// <summary>Initializes a new instance of the <see cref="PluginErrorText"/> class and starts to read.</summary>
    /// <param name="from">The error stream, closed here at its end. It is read to its end, also past what is kept, so the plugin never waits for a full pipe.</param>
    public PluginErrorText(TextReader from)
    {
        reader = new Thread(() => Read(from)) { IsBackground = true, Name = "plugin errors" };
        reader.Start();
    }

    /// <summary>Gets what was read until now, on one line.</summary>
    public string Text
    {
        get
        {
            lock (kept) return kept.ToString().ReplaceLineEndings(" ").Trim();
        }
    }

    /// <summary>Waits until the stream ended.</summary>
    /// <param name="atMost">The longest wait.</param>
    /// <returns>True when it ended.</returns>
    public bool WaitForEnd(TimeSpan atMost) => reader.Join(atMost);

    private void Read(TextReader from)
    {
        char[] part = new char[512];
        try
        {
            while (from.Read(part, 0, part.Length) is var got and > 0)
            {
                lock (kept) kept.Append(part, 0, Math.Min(got, Most - kept.Length));
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // a broken pipe: what was read until now is what there is
        }
        finally
        {
            from.Dispose();   // a process leaves a stream alone once somebody took it
        }
    }
}
