using System.Collections.Generic;
using System.Drawing;

namespace Ample.Setup
{
    /// <summary>Where the controls of the last page (the actions) sit, so that none covers another (the note about the restart once hid the tray hub box).</summary>
    internal static class ActionsLayout
    {
        internal const int PageWidth = 528;
        internal const int PageHeight = 258;
        internal const int RowHeight = 24;

        /// <summary>The line of "start the tray hub".</summary>
        internal static Rectangle StartHub(bool bothStudios) { return new Rectangle(0, 44 + Shift(bothStudios), PageWidth, RowHeight); }

        /// <summary>The line of the Tune-up switch "start the tray when I sign in" (below the hub line).</summary>
        internal static Rectangle TrayAtLogin(bool bothStudios) { return new Rectangle(0, 74 + Shift(bothStudios), PageWidth, RowHeight); }

        /// <summary>The note about restarting AMPLE: at the foot of the page, where no other control sits.</summary>
        internal static Rectangle RestartNote() { return new Rectangle(0, PageHeight - 36, 520, 36); }

        internal static int Shift(bool bothStudios) { return bothStudios ? 30 : 0; }

        /// <summary>The height of the tray switch line when it is shown (the web studio and the tray hub are both there), else 0.</summary>
        internal static int Tray(bool webPresent, bool hubPresent) { return webPresent && hubPresent ? 30 : 0; }

        /// <summary>The warning that the tray hub is not part of this installation.</summary>
        internal static Rectangle HubMissing(bool bothStudios, int tray) { return new Rectangle(0, 76 + Shift(bothStudios) + tray, 520, 40); }

        /// <summary>The warning that the tray hub needs the desktop runtime.</summary>
        internal static Rectangle HubRuntime(bool bothStudios, int tray) { return new Rectangle(0, 76 + Shift(bothStudios) + tray, 520, 84); }

        /// <summary>The warning that the Windows studio needs the desktop runtime (below the hub warning when the web studio is there).</summary>
        internal static Rectangle StudioRuntime(bool bothStudios, bool webPresent, int tray) { return new Rectangle(0, (webPresent ? 120 : 76) + Shift(bothStudios) + tray, 520, 60); }

        /// <summary>
        /// Every control of the actions page that is shown for one setup, with its name: the lines and warnings Wizard.BuildActions adds (one rule for the page and the test).
        /// </summary>
        internal static List<KeyValuePair<string, Rectangle>> Shown(bool bothStudios, bool webPresent, bool hubPresent, bool nativePresent, bool runtimeOk)
        {
            int tray = Tray(webPresent, hubPresent);
            List<KeyValuePair<string, Rectangle>> shown = new List<KeyValuePair<string, Rectangle>>();
            shown.Add(new KeyValuePair<string, Rectangle>("restart note", RestartNote()));
            if (tray > 0) shown.Add(new KeyValuePair<string, Rectangle>("tray switch", TrayAtLogin(bothStudios)));
            if (webPresent) shown.Add(new KeyValuePair<string, Rectangle>("hub line", StartHub(bothStudios)));
            if (webPresent && !hubPresent) shown.Add(new KeyValuePair<string, Rectangle>("hub missing", HubMissing(bothStudios, tray)));
            else if (hubPresent && !runtimeOk) shown.Add(new KeyValuePair<string, Rectangle>("hub runtime", HubRuntime(bothStudios, tray)));
            if (nativePresent && !runtimeOk && !hubPresent) shown.Add(new KeyValuePair<string, Rectangle>("studio runtime", StudioRuntime(bothStudios, webPresent, tray)));
            return shown;
        }
    }
}
