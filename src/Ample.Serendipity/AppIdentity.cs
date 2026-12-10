using System.Runtime.InteropServices;

namespace Ample.Serendipity;

/// <summary>
/// The AppUserModelID of the program: Windows groups the taskbar button, pins and jump lists by it. Without one Windows derives it from the path of the exe, so a pin broke
/// whenever the exe was renamed or moved. The Start-menu shortcut of the installer carries the same ID (Package.wxs, System.AppUserModel.ID).
/// </summary>
public static class AppIdentity
{
    /// <summary>The ID, the same in the program and in the installer's shortcut.</summary>
    public const string Id = "AMPLE.Serendipity";

    /// <summary>Gives this process the ID. Called first thing at the start, before a window exists. A Windows that cannot do it keeps its own choice.</summary>
    /// <returns>Whether the ID was set.</returns>
    public static bool Apply()
    {
        try
        {
            return SetCurrentProcessExplicitAppUserModelID(Id) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
