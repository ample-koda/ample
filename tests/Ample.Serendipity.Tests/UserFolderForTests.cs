using System.Runtime.CompilerServices;

namespace Ample.Serendipity.Tests;

/// <summary>The folder for temporary files of a test lies in the user folder, and the tests compare whole paths: here no folder is shown as ~, unless a test names one.</summary>
internal static class UserFolderForTests
{
    [ModuleInitializer]
    internal static void NoUserFolder() => UserFolderText.HomesForTests = [];
}
