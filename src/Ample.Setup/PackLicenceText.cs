using System;

namespace Ample.Setup
{
    /// <summary>The licence line of a sound pack on the Tune-up page: the short label of its kind and the full licence text next to it.</summary>
    internal static class PackLicenceText
    {
        /// <summary>
        /// For a pack that needs a credit, the warning (the credit is the thing to see). For the rest, the label ("CC0", "Free to use") and the licence text,
        /// so that a pack whose author only says it is free is never read as a CC0 pack.
        /// </summary>
        internal static string Describe(string label, string license, bool creditRequired, string author, bool installed)
        {
            label = label ?? "";
            license = license ?? "";
            if (creditRequired)
            {
                return "CREDIT REQUIRED. Creative Commons BY: if you publish music made with this pack you must credit "
                    + (string.IsNullOrEmpty(author) ? "its author" : author) + ". Most people do not want that: leave it unticked"
                    + (installed ? ", or use Remove to take it away" : "") + ". (" + license + ")";
            }

            string text = license.EndsWith(".", StringComparison.Ordinal) ? license : license + ".";
            // "Free to use": the author asks for nothing but gives no licence either, so it is not said as a right ("needed")
            string credit = label == "Free to use" ? "No credit asked by the author. " : "No credit needed. ";
            return (label.Length > 0 ? label + ". " : "") + credit + text;
        }
    }
}
