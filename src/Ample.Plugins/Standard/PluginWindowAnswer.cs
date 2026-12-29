namespace Ample.Plugins.Standard;

/// <summary>What a plugin did with the question to open its window.</summary>
internal enum PluginWindowOutcome
{
    /// <summary>The window is there.</summary>
    Opened,

    /// <summary>There is no window.</summary>
    Refused,

    /// <summary>The plugin has not said it yet.</summary>
    NoAnswer,
}

/// <summary>Waits for the first word of a plugin about the window it was asked for: it opened or told its size, or it closed.</summary>
internal sealed class PluginWindowAnswer
{
    /// <summary>How long a plugin gets to open its window.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource<bool> said = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A message of the plugin.</summary>
    /// <param name="type">Its type; one that is not about the window counts for nothing.</param>
    public void Hear(string type)
    {
        if (type is "gui.opened" or "gui.size") said.TrySetResult(true);
        else if (type is "gui.closed") Gone();
    }

    /// <summary>The window closed or the plugin ended. After the window opened this changes nothing.</summary>
    public void Gone() => said.TrySetResult(false);

    /// <summary>Waits for the answer.</summary>
    /// <param name="patience">The longest wait.</param>
    /// <returns>What the plugin did.</returns>
    public async Task<PluginWindowOutcome> WaitAsync(TimeSpan patience)
    {
        if (!said.Task.IsCompleted && await Task.WhenAny(said.Task, Task.Delay(patience)).ConfigureAwait(false) != said.Task) return PluginWindowOutcome.NoAnswer;
        return await said.Task.ConfigureAwait(false) ? PluginWindowOutcome.Opened : PluginWindowOutcome.Refused;
    }
}
