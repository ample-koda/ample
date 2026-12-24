namespace Ample.Serendipity;

/// <summary>A new check of a song whose own text did not change, because files it reads were replaced (another branch, a restored backup).</summary>
public sealed partial class SongDocument
{
    /// <summary>Checks the song again soon: its modules and components can be other ones now.</summary>
    internal void CheckAgain()
    {
        if (closed) return;
        checkedText = null;
        checkTimer.Stop();
        checkTimer.Start();
    }
}
