using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>Owns the latest waveform read on the UI thread, until its worker has finished.</summary>
internal sealed class WaveformRead
{
    private CancellationTokenSource? current;

    public void Cancel()
    {
        CancellationTokenSource? read = current;
        current = null;
        read?.Cancel();
    }

    public async Task RunAsync(Func<CancellationToken, Task> run)
    {
        Cancel();
        using CancellationTokenSource read = new();
        current = read;
        try
        {
            await run(read.Token);
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested)
        {
            // The read was replaced or its owner closed.
        }
        finally
        {
            if (ReferenceEquals(current, read)) current = null;
        }
    }

    public Task ReadFineAsync(Func<CancellationToken, WavePeaks?> read, Action<WavePeaks?> show) => RunAsync(async stop =>
    {
        WavePeaks? peaks;
        try
        {
            peaks = await Task.Run(() => read(stop), stop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException
            or InvalidDataException or AmpleException)
        {
            peaks = null;   // a take that is gone or damaged: nothing of another block stays in its place
        }

        if (!stop.IsCancellationRequested) show(peaks);
    });
}
