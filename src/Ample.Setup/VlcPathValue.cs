using System;

namespace Ample.Setup
{
    /// <summary>The value of VLC_PLUGIN_PATH: a list of folders separated by ';', of which AMPLE adds and checks only its own.</summary>
    internal static class VlcPathValue
    {
        /// <summary>True when the value holds the folder (case and a trailing backslash do not count).</summary>
        internal static bool Holds(string value, string folder)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string want = folder.TrimEnd('\\');
            foreach (string part in value.Split(';'))
            {
                if (string.Equals(part.Trim().Trim('"').TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>The value with the folder added at the end; another program's folders stay, in their order.</summary>
        internal static string Added(string value, string folder)
        {
            if (Holds(value, folder)) return value;
            string kept = (value ?? string.Empty).TrimEnd(';');
            return kept.Length == 0 ? folder : kept + ";" + folder;
        }
    }
}
