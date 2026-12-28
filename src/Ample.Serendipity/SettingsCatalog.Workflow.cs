namespace Ample.Serendipity;

public static partial class SettingsCatalog
{
    /// <summary>The category of the workflow, first in the settings.</summary>
    public const string WorkflowCategory = "Workflow";

    // the workflow, whether a project may choose it, and every behaviour that has no older setting of its own (the key profile and the mouse are under Shortcuts and Controls)
    private static IEnumerable<SettingItem> WorkflowItems()
    {
        yield return new(WorkflowCategory, "Workflow",
            WorkflowTexts.SettingsNote,
            SettingKind.Choice, 0, 0,
            s => Workflow.Known(s.WorkflowChoice.Chosen), (s, v) => WorkflowRules.Choose(s, (string)v))
        {
            Choices = () => [(Workflow.Ample, "AMPLE"), (Workflow.Nectar, "Nectar")],
        };
        yield return new(WorkflowCategory, "Projects may choose the workflow",
            "A project can set a workflow under Tools, Project settings. Switch this off to use your own workflow in every project.", SettingKind.Toggle, 0, 0,
            s => s.WorkflowChoice.ProjectsChoose, (s, v) => s.WorkflowChoice.ProjectsChoose = (bool)v);
        foreach (BehaviourText text in WorkflowTexts.Behaviours)
        {
            if (text.WebOnly || text.Key is WorkflowRules.Keys or WorkflowRules.Mouse or "transport.start") continue;   // the start mode is "Start in" under Audio & playback
            yield return new(WorkflowCategory, text.Title, "The workflow sets this. What you choose here stays when you switch.", SettingKind.Choice, 0, 0,
                s => Workflow.ValueOf(text.Key, StudioBehaviour.Current, s.WorkflowChoice.Own),
                (s, v) => WorkflowRules.Set(s, text.Key, (string)v, StudioBehaviour.Current))
            {
                Choices = () => [.. text.Values],
                Behaviour = text.Key,
            };
        }
    }
}
