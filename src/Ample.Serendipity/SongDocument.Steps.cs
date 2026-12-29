namespace Ample.Serendipity;

/// <summary>The step editors' wishes of a song (plan/native-studio-gaps.md F7): hear a sample of a voice, and play a block in a loop while its steps are edited.</summary>
public sealed partial class SongDocument
{
    /// <summary>Raised when a step editor asks to start or stop playing a block in a loop (its name).</summary>
    public event Action<string>? BlockLoopRequested;

    /// <summary>Gets the block that plays in a loop for its step editor, or null (set by the window that plays it).</summary>
    public string? LoopingBlock { get; private set; }

    /// <summary>Raised when another block loops, or none does any more: also when the loop could not start.</summary>
    public event Action? LoopShown;

    /// <summary>Asks to play a block on its own (as its play button does; again: stop), F9.</summary>
    /// <param name="block">The block.</param>
    public void PlayBlockAlone(string block) => BlockPlayRequested?.Invoke(block, null);

    /// <summary>Asks to play a block in a loop, or to stop it when it loops already.</summary>
    /// <param name="block">The block.</param>
    public void RequestBlockLoop(string block) => BlockLoopRequested?.Invoke(block);

    /// <summary>Shows which block loops (null: none); the window draws the Properties again so the Loop button says so.</summary>
    /// <param name="block">The block, or null.</param>
    /// <returns>True when it changed.</returns>
    public bool ShowBlockLoop(string? block)
    {
        if (LoopingBlock == block) return false;
        LoopingBlock = block;
        LoopShown?.Invoke();
        return true;
    }

    /// <summary>Plays the sample of a voice of a drums block (Listen): a project path, read when it is inside the project and small enough.</summary>
    /// <param name="path">The project path of the WAV.</param>
    public void ListenToSample(string path)
    {
        if (DrumKitVoices.ReadSample(ProjectRoot, path) is not { } wav)
        {
            StatusChanged?.Invoke($"{path} cannot be played: it is not in the project, or it is not a small WAV.");
            return;
        }

        NotePreview.Shared.PlaySound(wav, 60, 100);
        StatusChanged?.Invoke("Listening to " + path + ".");
    }
}
