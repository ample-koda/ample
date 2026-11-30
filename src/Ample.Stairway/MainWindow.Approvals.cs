using System.Windows;
using Ample.Plugins;

namespace Ample.Stairway;

/// <summary>Security finding 81: what a project asks of this machine for its AI plugins is approved once by the person, when the project opens.</summary>
public partial class MainWindow
{
    // not in a picture run: no one would answer
    private void AskPluginApprovals(StudioSession opened)
    {
        if (PictureRun) return;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(opened, session)) return;
            foreach (MachineRequest request in opened.PendingPluginApprovals())
            {
                string question = MachineSettings.Describe(request) + "\nOnly say yes when you know this project and these programs. Allow it on this computer?";
                MessageBoxResult answer = MessageBox.Show(
                    this, question, "This project wants to start programs", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer == MessageBoxResult.Yes) MachineSettings.Approve(opened.ProjectRoot, request);
            }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
