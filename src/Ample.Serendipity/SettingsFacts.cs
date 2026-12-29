using System.Globalization;

namespace Ample.Serendipity;

/// <summary>What the Studio uses at this moment, beside what the settings hold.</summary>
/// <param name="Devices">The output devices that are connected.</param>
/// <param name="Threads">The background build threads in use.</param>
/// <param name="MemoryMb">The background build memory in use, in MB.</param>
/// <param name="Theme">The theme in use.</param>
/// <param name="Workflow">The workflow in use.</param>
public sealed record SettingsFacts(IReadOnlyList<(string Id, string Name)> Devices, int Threads, long MemoryMb, string Theme, string Workflow)
{
    /// <summary>Reads what is in use now.</summary>
    /// <returns>The facts.</returns>
    public static SettingsFacts Read() => new(
        AudioDevices.List(), Playback.PulseProject.BackgroundParallelism, Ample.Audio.Engine.ScratchPool.BudgetBytes / (1024 * 1024), StudioTheme.Current, StudioBehaviour.Current);

    /// <summary>Says what really counts for a setting, when that is not simply its value.</summary>
    /// <param name="id">The id of the setting.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>The line under the setting, or null when there is nothing to say.</returns>
    public string? Say(string id, StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        PlaybackSettings play = settings.Playback;
        return id switch
        {
            "audio.output-device" when Gone(play.OutputDeviceId) => "The device you chose is not connected. The default device of Windows plays.",
            "audio.cue-device" when Gone(play.CueDeviceId) => "The device you chose is not connected. There is no headphone cue.",
            "build.threads" when play.EffectiveBackgroundThreads() != Threads => $"In use now: {Cores(Threads)}. Your change counts from the next start.",
            "build.threads" when play.BackgroundBuildThreads <= 0 => $"Automatic: {Cores(Threads)}.",
            "build.memory" when play.BackgroundBuildMemoryMb != MemoryMb =>
                string.Create(CultureInfo.CurrentCulture, $"In use now: {MemoryMb} MB. Your change counts from the next start."),
            "look.theme" when StudioTheme.Known(settings.Appearance.Theme) != Theme => $"In use now: {NameOf(Theme)}. Your change counts from the next start.",
            "workflow" when Serendipity.Workflow.Known(settings.WorkflowChoice.Chosen) is { } own && own != Workflow =>
                $"This project uses {WorkflowTexts.Title(Workflow)}. Your own choice is {WorkflowTexts.Title(own)}.",
            _ => null,
        };
    }

    /// <summary>Tells whether a chosen device is not connected.</summary>
    /// <param name="device">The id that was chosen; empty for the default.</param>
    /// <returns>True when it is gone.</returns>
    public bool Gone(string? device) => !string.IsNullOrEmpty(device) && AudioDevices.Resolve(device, Devices) != device;

    private static string Cores(int threads) => $"{threads} of {Environment.ProcessorCount} cores";

    private static string NameOf(string theme) => StudioTheme.Choices.First(c => c.Value == StudioTheme.Known(theme)).Label;
}
