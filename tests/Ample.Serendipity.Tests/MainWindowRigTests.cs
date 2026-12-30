using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>A dialog that nobody expects never keeps the shared window thread: the rig closes it and the check fails with its name, also when the dialog has no focus.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MainWindowRigTests
{
    [Fact]
    public void A_dialog_without_the_focus_that_nobody_expects_is_closed_and_named()
    {
        bool? active = null;
        Exception thrown = Assert.ThrowsAny<Exception>(() => MainWindowRig.Check(rig =>
        {
            Window dialog = new() { Title = "Nobody expects this", Width = 200, Height = 100, Owner = rig.Window, ShowActivated = false, ShowInTaskbar = false };
            // Windows can give it the focus all the same
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() => SetActiveWindow(IntPtr.Zero), System.Windows.Threading.DispatcherPriority.Background);
            dialog.Closing += (_, _) => active = dialog.IsActive;
            dialog.ShowDialog();
        }));
        Assert.True(active == false, $"the dialog had the focus ({active}), so this test shows nothing: {thrown.Message}");
        Assert.Contains("Nobody expects this", thrown.Message, StringComparison.Ordinal);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr window);
}
