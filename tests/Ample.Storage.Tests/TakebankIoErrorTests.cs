using Ample.Audio.IO;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// "SQLite Error 10: disk I/O error" alone cannot tell a full disk from a lock or a driver fault (plan/takebank step 2): the takebank adds the extended
/// code and the free space of its drive, and keeps the type and the codes so callers that catch a SqliteException still do.
/// </summary>
[Trait("Category", "Takebank")]
public sealed class TakebankIoErrorTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-ioerr-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
    }

    private Takebank Bank() => Takebank.Open(new PhysicalFileSystem(), new FakeClock(DateTimeOffset.UnixEpoch), root);

    [Theory]
    [InlineData(10, 4874)]   // SQLITE_IOERR_SHMSIZE: the shared-memory file could not grow
    [InlineData(10, 778)]    // SQLITE_IOERR_WRITE
    [InlineData(13, 13)]     // SQLITE_FULL
    public void A_disk_error_names_its_extended_code_and_the_free_space(int code, int extended)
    {
        SqliteException plain = new("SQLite Error 10: 'disk I/O error'.", code, extended);

        SqliteException explained = Assert.IsType<SqliteException>(Bank().Explained(plain));

        Assert.Equal(code, explained.SqliteErrorCode);
        Assert.Equal(extended, explained.SqliteExtendedErrorCode);
        Assert.Matches($@"\ASQLite Error 10: 'disk I/O error'\. \(SQLite extended code {extended}; [0-9]+(\.[0-9])? MB free on the drive of the takebank\)\z",
            explained.Message);
    }

    [Fact]
    public void Other_errors_are_left_as_they_are()
    {
        Assert.Null(Bank().Explained(new SqliteException("SQLite Error 5: 'database is locked'.", 5, 5)));
    }
}
