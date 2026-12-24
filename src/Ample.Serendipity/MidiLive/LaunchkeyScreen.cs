using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>The display of a Launchkey as a screen (M25, LK8): it packs a frame into the bytes of the guide and hears when the device took it. Two buffers in turn: a frame
/// that waits for a slow driver keeps its bytes while the next one is made, and no frame makes garbage here.</summary>
/// <param name="mini">A Mini.</param>
/// <param name="target">20h, the display that stays, or 21h, the one for a moment (p20).</param>
/// <param name="send">Sends to the DAW port; false when it is gone.</param>
/// <param name="busy">Whether something for that port did not leave yet; null: never.</param>
public sealed class LaunchkeyScreen(bool mini, int target, Func<byte[], bool> send, Func<bool>? busy = null) : IScreenOutput
{
    private readonly byte[][] messages = [new byte[LaunchkeyProtocol.BitmapBytes], new byte[LaunchkeyProtocol.BitmapBytes]];
    private readonly byte[] overMessage = new byte[LaunchkeyProtocol.BitmapBytes];
    private int turn;
    private int tried;
    private int answered;

    /// <inheritdoc/>
    public event Action? Ready;

    /// <inheritdoc/>
    public int Width => LaunchkeyProtocol.ScreenWidth;

    /// <inheritdoc/>
    public int Height => LaunchkeyProtocol.ScreenHeight;

    /// <inheritdoc/>
    public bool OwnText => true;

    /// <inheritdoc/>
    public bool IsBusy => busy?.Invoke() == true;

    /// <inheritdoc/>
    public bool Answers => true;

    /// <inheritdoc/>
    // the device can cover a picture with a display of its own (p17), and gives no sign of it
    public int RefreshMs => 1000;

    /// <inheritdoc/>
    public bool Send(PixelCanvas frame)
    {
        turn ^= 1;
        byte[] message = messages[turn];
        LaunchkeyProtocol.Bitmap(mini, target, frame, message);
        return send(message);
    }

    /// <inheritdoc/>
    public void Over(PixelCanvas frame)
    {
        if (target != LaunchkeyProtocol.ScreenStill) return;
        Volatile.Write(ref answered, 0);
        LaunchkeyProtocol.Bitmap(mini, LaunchkeyProtocol.ScreenMoment, frame, overMessage);
        send(overMessage);
        send(LaunchkeyProtocol.Show(mini, LaunchkeyProtocol.ScreenMoment));
        Interlocked.Increment(ref tried);
    }

    /// <summary>Gets how often a frame was tried over the picture the device shows while Shift is down.</summary>
    public int Tried => Volatile.Read(ref tried);

    /// <summary>Gets how many frames the device took since the last of them.</summary>
    public int Answered => Volatile.Read(ref answered);

    /// <inheritdoc/>
    public void Clear() => send(LaunchkeyProtocol.Hide(mini, target));

    /// <summary>Hears a system exclusive message of the device, on the thread of the driver.</summary>
    /// <param name="heard">The message.</param>
    public void Hear(byte[] heard)
    {
        if (!LaunchkeyProtocol.IsBitmapAnswer(heard)) return;
        Interlocked.Increment(ref answered);
        Ready?.Invoke();
    }
}
