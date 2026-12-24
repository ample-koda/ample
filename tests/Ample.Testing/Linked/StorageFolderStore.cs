#nullable enable
using System.Runtime.CompilerServices;

namespace Ample.Tests.Common;

/// <summary>
/// A test run keeps the accepted storage folders (SA-05) in a file of its own, never in the AMPLE folder of the person who runs it.
/// Linked into every test project by tests/Directory.Build.props.
/// </summary>
internal static class StorageFolderStore
{
#pragma warning disable CA2255 // the variable must stand before the first test of the assembly
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Use()
    {
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ample-test-folders-{Environment.ProcessId}.json");
        // test-pattern-ok: set once for the whole process, before its first test, and never changed after
        Environment.SetEnvironmentVariable("AMPLE_STORAGE_FOLDERS", file);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { System.IO.File.Delete(file); }
            catch (System.IO.IOException) { /* a leftover in the temp folder does no harm */ }
        };
    }
}
