using System.Buffers.Binary;
using ResourceForkReader.Records;

namespace ResourceForkReader.Tests;

public class FontHeaderTableTests
{
    // The creation date is at offset 20 and the modification date at offset 28.
    private static FontHeaderTable Create(long creation, long modification)
    {
        var data = new byte[FontHeaderTable.Size];
        BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(20), creation);
        BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(28), modification);
        return new FontHeaderTable(data);
    }

    [Fact]
    public void Dates_PositiveSeconds_AreUtcAfter1904()
    {
        // 3,000,000,000 seconds is past the largest 32-bit signed value, so it checks all 64 bits are read.
        var table = Create(0, 3_000_000_000);

        Assert.Equal(0, table.CreationDateValue);
        Assert.Equal(new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc), table.CreationDate);
        Assert.Equal(DateTimeKind.Utc, table.CreationDate!.Value.Kind);
        Assert.Equal(3_000_000_000, table.ModificationDateValue);
        Assert.Equal(new DateTime(1999, 1, 24, 5, 20, 0, DateTimeKind.Utc), table.ModificationDate);
    }

    [Fact]
    public void Dates_NegativeSeconds_AreBefore1904()
    {
        var table = Create(-86_400, -1);

        Assert.Equal(-86_400, table.CreationDateValue);
        Assert.Equal(new DateTime(1903, 12, 31, 0, 0, 0, DateTimeKind.Utc), table.CreationDate);
        Assert.Equal(new DateTime(1903, 12, 31, 23, 59, 59, DateTimeKind.Utc), table.ModificationDate);
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    [InlineData(-61_000_000_000)]
    [InlineData(260_000_000_000)]
    public void Dates_OutsideDateTimeRange_AreNullAndKeepTheValue(long seconds)
    {
        var table = Create(seconds, seconds);

        Assert.Equal(seconds, table.CreationDateValue);
        Assert.Null(table.CreationDate);
        Assert.Equal(seconds, table.ModificationDateValue);
        Assert.Null(table.ModificationDate);
    }
}
