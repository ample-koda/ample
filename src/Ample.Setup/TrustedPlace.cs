using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Ample.Setup
{
    /// <summary>One permission of a file or folder: who, which rights, and whether it only counts for what is made inside later.</summary>
    internal struct Grant
    {
        internal string Sid;
        internal uint Rights;
        internal bool InheritOnly;
    }

    /// <summary>The owner and the permissions (allowed ones) of a file or folder.</summary>
    internal sealed class Permissions
    {
        internal string Owner;
        internal List<Grant> Grants = new List<Grant>();
    }

    /// <summary>
    /// Whether only Windows and administrators can change a place (security finding 179). The elevated copy of the wizard writes into the VLC folder that the
    /// registry names and starts a program there, and it starts the winget in WindowsApps. A VLC that somebody installed in <c>C:\VLC</c> can be written by every
    /// program, and then each of these steps would hand over the administrator. In a place that passes, nobody without those rights can put a link or a
    /// changed file either, also not between the check and the use.
    /// </summary>
    internal static class TrustedPlace
    {
        // SYSTEM, the administrators, TrustedInstaller (owns the files of Windows and Program Files)
        private static readonly HashSet<string> Trusted = new HashSet<string>(StringComparer.Ordinal)
        {
            "S-1-5-18", "S-1-5-32-544", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464",
        };

        // whoever has one of these can take the item away or give itself every right: delete, delete a child, change permissions, take ownership, and the generic "all"
        private const uint Replace = 0x00010000 | 0x00000040 | 0x00040000 | 0x00080000 | 0x10000000;

        // these too change what is in it: write, append (make a folder), attributes, extended attributes, the generic "write"
        private const uint Change = Replace | 0x00000002 | 0x00000004 | 0x00000010 | 0x00000100 | 0x40000000;

        /// <summary>
        /// The reason a file or folder is not trusted, or null. Every folder above it is looked at too: no link on the way, and nobody else who can put
        /// something in its place. With <paramref name="inside"/> everything in the folder must pass as well.
        /// </summary>
        /// <param name="path">A full path.</param>
        /// <param name="inside">True to look at everything in the folder.</param>
        /// <param name="read">Gives the permissions of a path (a test gives its own).</param>
        internal static string Problem(string path, bool inside, Func<string, Permissions> read = null)
        {
            read = read ?? Read;
            string full = Path.GetFullPath(path);
            string problem = One(full, Change, read);
            for (string up = Path.GetDirectoryName(full); problem == null && !string.IsNullOrEmpty(up); up = Path.GetDirectoryName(up)) problem = One(up, Replace, read);
            if (problem != null || !inside) return problem;
            Stack<string> folders = new Stack<string>();
            folders.Push(full);
            while (folders.Count > 0)
            {
                foreach (FileSystemInfo item in new DirectoryInfo(folders.Pop()).GetFileSystemInfos())
                {
                    problem = One(item.FullName, Change, read);   // a link is a problem, so none is followed
                    if (problem != null) return problem;
                    if (item is DirectoryInfo) folders.Push(item.FullName);
                }
            }

            return null;
        }

        private static string One(string path, uint rights, Func<string, Permissions> read)
        {
            // the root of a drive always has the mark of no link; File.GetAttributes looks at the link itself, not at where it leads
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return path + " is a link";
            Permissions found = read(path);
            if (!Trusted.Contains(found.Owner ?? string.Empty)) return path + " belongs to an account that is no administrator";
            foreach (Grant grant in found.Grants)
            {
                if (!grant.InheritOnly && (grant.Rights & rights) != 0 && !Trusted.Contains(grant.Sid)) return path + " can be changed without administrator permission";
            }

            return null;
        }

        private static Permissions Read(string path)
        {
            const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Access;
            FileSystemSecurity security = Directory.Exists(path)
                ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl(Sections)
                : new FileInfo(path).GetAccessControl(Sections);
            // the bytes, not GetAccessRules: that one leaves out the entries with a condition
            RawSecurityDescriptor raw = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
            Permissions found = new Permissions { Owner = raw.Owner == null ? null : raw.Owner.Value };
            if (raw.DiscretionaryAcl == null) throw new UnauthorizedAccessException(path + " has no list of permissions, so everybody can change it.");
            foreach (GenericAce entry in raw.DiscretionaryAcl)
            {
                QualifiedAce ace = entry as QualifiedAce;
                if (ace == null) throw new UnauthorizedAccessException(path + " has a permission that this program does not know.");
                if (ace.AceQualifier != AceQualifier.AccessAllowed) continue;
                found.Grants.Add(new Grant { Sid = ace.SecurityIdentifier.Value, Rights = unchecked((uint)ace.AccessMask), InheritOnly = (ace.AceFlags & AceFlags.InheritOnly) != 0 });
            }

            return found;
        }
    }
}
