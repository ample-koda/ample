using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// A takebank written by a newer AMPLE (a newer version of one of its parts in <c>schema_parts</c>, or a part this code does not know) is refused with
/// AMP5206 before anything is written to it, for a writer and for a reader alike (issue 2520). The list of parts this code knows is checked against
/// every part the sources create, so a new part or a version bump cannot be forgotten in <see cref="TakeDatabase.KnownParts"/>.
/// </summary>
public sealed class TakebankSchemaPartsTests
{
    private static void SetPart(string root, string part, int version)
    {
        SqliteConnection.ClearAllPools();
        using SqliteConnection c = new($"Data Source={Path.Combine(root, ".ample", "history.db")};Pooling=False");
        c.Open();
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO schema_parts (part, version) VALUES ($part, $version)";
        cmd.Parameters.AddWithValue("$part", part);
        cmd.Parameters.AddWithValue("$version", version);
        cmd.ExecuteNonQuery();
    }

    private static long TakebankVersion(string root)
    {
        SqliteConnection.ClearAllPools();
        using SqliteConnection c = new($"Data Source={Path.Combine(root, ".ample", "history.db")};Pooling=False;Mode=ReadOnly");
        c.Open();
        using SqliteCommand cmd = c.CreateCommand();
        cmd.CommandText = "SELECT version FROM schema_parts WHERE part = 'takebank'";
        return (long)cmd.ExecuteScalar()!;
    }

    [Theory]
    [InlineData("takebank", 2, "version 2 of its part 'takebank'")]
    [InlineData("segment_blobs", 9, "version 9 of its part 'segment_blobs'")]
    [InlineData("time_machine", 1, "a part 'time_machine' this AMPLE does not know")]
    public async Task A_takebank_of_a_newer_AMPLE_is_refused_by_the_writer_and_the_reader(string part, int version, string said)
    {
        (string root, Takebank _) = await TakeFixtures.NewBankAsync();
        try
        {
            SetPart(root, part, version);
            AmpleException writer = Assert.Throws<AmpleException>(() => Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root));
            Assert.Equal("AMP5206", writer.DiagnosticCode);
            Assert.Contains(said, writer.Message, StringComparison.Ordinal);
            AmpleException reader = Assert.Throws<AmpleException>(() => Takebank.OpenReadOnly(new PhysicalFileSystem(), new SystemClock(), root));
            Assert.Equal("AMP5206", reader.DiagnosticCode);
            Assert.Equal(part == "takebank" ? version : 1, TakebankVersion(root));   // the refusals left the row as the test wrote it
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_takebank_of_this_version_and_one_of_an_older_part_open()
    {
        (string root, Takebank _) = await TakeFixtures.NewBankAsync();
        try
        {
            SetPart(root, "segment_blobs", 0);   // an older part is upgraded by its own code, never refused
            Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            Takebank.OpenReadOnly(new PhysicalFileSystem(), new SystemClock(), root);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public void Every_part_the_sources_create_is_known_with_its_version()
    {
        Regex insert = new(@"INSERT OR IGNORE INTO schema_parts \(part, version\) VALUES \('(?<part>[a-z_]+)', (?<version>\d+)\)", RegexOptions.CultureInvariant);
        Dictionary<string, int> found = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoRoot.Folder, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            foreach (Match m in insert.Matches(File.ReadAllText(file)))
            {
                found[m.Groups["part"].Value] = int.Parse(m.Groups["version"].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        Assert.Contains("takebank", found.Keys);   // the scan reads the sources at all
        Assert.Equal(found.OrderBy(p => p.Key, StringComparer.Ordinal), TakeDatabase.KnownParts.OrderBy(p => p.Key, StringComparer.Ordinal));
    }
}
