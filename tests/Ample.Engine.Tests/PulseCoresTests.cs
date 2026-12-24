namespace Ample.Engine.Tests;

/// <summary>The physical cores a process may use, from the records Windows gives.</summary>
public sealed class PulseCoresTests
{
    [Fact]
    public void An_affinity_that_cannot_be_asked_counts_every_core_and_never_more_than_the_process_may_use()
    {
        byte[] four = Records((0x03, 0), (0x0C, 0), (0x30, 0), (0xC0, 0));
        Exception[] failures = [new System.ComponentModel.Win32Exception(5), new InvalidOperationException(), new PlatformNotSupportedException()];
        foreach (Exception failure in failures)
        {
            Assert.Equal(4, PulseCores.CountFrom(() => four, () => throw failure, 8));
            Assert.Equal(2, PulseCores.CountFrom(() => four, () => throw failure, 2));
        }

        Assert.Equal(1, PulseCores.CountFrom(() => four, () => 0x03, 2));
    }

    [Fact]
    public void Records_that_cannot_be_read_give_half_the_logical_processors_and_at_least_one()
    {
        Assert.Equal(8, PulseCores.CountFrom(() => throw new EntryPointNotFoundException(), () => 0xFF, 16));
        Assert.Equal(8, PulseCores.CountFrom(() => [], () => 0xFF, 16));
        Assert.Equal(8, PulseCores.CountFrom(null, () => 0xFF, 16));   // not Windows, or a 32-bit process, whose records have another layout
        Assert.Equal(1, PulseCores.CountFrom(null, () => 0xFF, 1));
        Assert.InRange(PulseCores.Physical, 1, PulseCores.Logical);
    }

    [Theory]
    [InlineData(0xFFUL, 4)]   // a machine of 4 cores with 2 threads each, all of it
    [InlineData(0x0FUL, 2)]   // start /affinity F: 4 logical processors are 2 cores
    [InlineData(0x55UL, 4)]   // one thread of every core
    [InlineData(0x01UL, 1)]
    [InlineData(0UL, 4)]      // not known
    public void Only_the_cores_the_process_may_use_count(ulong allowed, int cores)
        => Assert.Equal(cores, PulseCores.CoresIn(Records((0x03, 0), (0x0C, 0), (0x30, 0), (0xC0, 0)), allowed));

    [Fact]
    public void Performance_and_efficiency_cores_each_count_once()
        => Assert.Equal(3, PulseCores.CoresIn(Records((0x03, 0), (0x04, 0), (0x08, 0)), 0x0F));

    [Fact]
    public void With_more_processor_groups_every_core_counts()
        => Assert.Equal(3, PulseCores.CoresIn(Records((0x03, 0), (0x0C, 0), (0x03, 1)), 0x03));

    [Fact]
    public void Records_that_stop_halfway_or_have_no_size_end_the_count()
    {
        byte[] records = Records((0x03, 0), (0x0C, 0));
        Assert.Equal(1, PulseCores.CoresIn(records.AsSpan(0, 60), 0xFF));
        Assert.Equal(0, PulseCores.CoresIn(new byte[96], 0xFF));
        Assert.Equal(0, PulseCores.CoresIn([], 0xFF));
    }

    // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX of a core in a 64-bit process: 48 bytes, the mask at 32, its group at 40
    private static byte[] Records(params (ulong Mask, ushort Group)[] cores)
    {
        byte[] all = new byte[cores.Length * 48];
        for (int i = 0; i < cores.Length; i++)
        {
            Span<byte> core = all.AsSpan(i * 48, 48);
            BitConverter.TryWriteBytes(core[4..], 48);
            BitConverter.TryWriteBytes(core[30..], (ushort)1);
            BitConverter.TryWriteBytes(core[32..], cores[i].Mask);
            BitConverter.TryWriteBytes(core[40..], cores[i].Group);
        }

        return all;
    }
}
