using ResourceForkReader.Records;

namespace ResourceForkReader.Tests;

public class StringResourceWritingTests
{
    public static TheoryData<string> Strings() =>
    [
        "",
        "Hello",
        "Café ™ π ¤ ",
        new string('x', StringRecord.MaxLength),
        "\0 and \r",
    ];

    [Theory]
    [MemberData(nameof(Strings))]
    public void StringRecord_GetBytes_RoundTrips(string value)
    {
        byte[] data = StringRecord.GetBytes(value);

        Assert.Equal(1 + value.Length, data.Length);
        Assert.Equal(value.Length, data[0]);
        Assert.Equal(data.Length, StringRecord.GetByteCount(value));
        var record = new StringRecord(data);
        Assert.Equal(value, record.Value);
        Assert.Empty(record.RemainingData);
    }

    [Fact]
    public void StringRecord_GetBytes_EncodesMacOSRoman()
    {
        Assert.Equal([3, 0x8E, 0xAA, 0xF0], StringRecord.GetBytes("é™\uF8FF"));
    }

    [Fact]
    public void StringRecord_Write_WritesIntoTheSpan()
    {
        Span<byte> destination = stackalloc byte[8];
        destination.Fill(0xFF);

        Assert.Equal(3, StringRecord.Write("ab", destination));
        Assert.Equal([2, (byte)'a', (byte)'b', 0xFF], destination[..4].ToArray());
    }

    [Fact]
    public void StringRecord_TooLong_Throws()
    {
        string value = new('x', StringRecord.MaxLength + 1);

        Assert.Throws<ArgumentException>("value", () => StringRecord.GetBytes(value));
        Assert.Throws<ArgumentException>("value", () => StringRecord.GetByteCount(value));
    }

    [Fact]
    public void StringRecord_CharacterMacOSRomanLacks_Throws()
    {
        Assert.Throws<ArgumentException>("value", () => StringRecord.GetBytes("日本"));
    }

    [Fact]
    public void StringRecord_ShortDestination_Throws()
    {
        Assert.Throws<ArgumentException>("destination", () => StringRecord.Write("abc", new byte[3]));
    }

    [Theory]
    [MemberData(nameof(Strings))]
    public void StringWordCountRecord_GetBytes_RoundTrips(string value)
    {
        byte[] data = StringWordCountRecord.GetBytes(value);

        Assert.Equal(2 + value.Length, data.Length);
        Assert.Equal(data.Length, StringWordCountRecord.GetByteCount(value));
        Assert.Equal(value, new StringWordCountRecord(data).Value);
    }

    [Fact]
    public void StringWordCountRecord_HoldsMoreThan255Characters()
    {
        string value = new('w', 300);

        byte[] data = StringWordCountRecord.GetBytes(value);

        Assert.Equal([0x01, 0x2C], data[..2]);
        Assert.Equal(value, new StringWordCountRecord(data).Value);
    }

    [Fact]
    public void StringWordCountRecord_TooLong_Throws()
    {
        string value = new('x', StringWordCountRecord.MaxLength + 1);

        Assert.Throws<ArgumentException>("value", () => StringWordCountRecord.GetBytes(value));
    }

    [Fact]
    public void StringListRecord_GetBytes_RoundTrips()
    {
        string[] values = ["One", "", "Café", new string('z', StringListRecord.MaxLength)];

        byte[] data = StringListRecord.GetBytes(values);

        Assert.Equal(2 + (1 + 3) + (1 + 0) + (1 + 4) + (1 + 255), data.Length);
        Assert.Equal(data.Length, StringListRecord.GetByteCount(values));
        Assert.Equal([0, 4, 3, (byte)'O'], data[..4]);
        Assert.Equal(values, new StringListRecord(data).Values);
    }

    [Fact]
    public void StringListRecord_GetBytes_Empty()
    {
        Assert.Equal([0, 0], StringListRecord.GetBytes());
        Assert.Empty(new StringListRecord(StringListRecord.GetBytes([])).Values);
    }

    [Fact]
    public void StringListRecord_GetBytes_TakesTheValuesOfARecord()
    {
        var record = new StringListRecord(StringListRecord.GetBytes("a", "b"));

        Assert.Equal(StringListRecord.GetBytes("a", "b"), StringListRecord.GetBytes(record.Values));
    }

    [Fact]
    public void StringListRecord_BadString_Throws()
    {
        Assert.Throws<ArgumentException>("values", () => StringListRecord.GetBytes("ok", new string('x', 256)));
        Assert.Throws<ArgumentException>("values", () => StringListRecord.GetBytes("ok", "日"));
        Assert.Throws<ArgumentNullException>("values", () => StringListRecord.GetBytes("ok", null!));
        Assert.Throws<ArgumentNullException>("values", () => StringListRecord.GetBytes((IEnumerable<string>)null!));
    }

    [Fact]
    public void StringListRecord_TooManyStrings_Throws()
    {
        string[] values = new string[StringListRecord.MaxCount + 1];
        Array.Fill(values, "");

        Assert.Throws<ArgumentException>("values", () => StringListRecord.GetBytes(values));
    }

    [Fact]
    public void StringListRecord_ShortDestination_Throws()
    {
        Assert.Throws<ArgumentException>("destination", () => StringListRecord.Write(["abc"], new byte[5]));
    }

    [Fact]
    public void StringListRecord_TruncatedData_Throws()
    {
        byte[] data = StringListRecord.GetBytes("abc");

        Assert.Throws<ArgumentException>("data", () => new StringListRecord(data.AsSpan(0, data.Length - 1)));
    }

    [Fact]
    public void Builder_WritesStringResourcesTheRecordsRead()
    {
        var builder = new ResourceForkBuilder();
        builder.Add("STR ", 128, StringRecord.GetBytes("Greetings"));
        builder.Add("STR#", 129, StringListRecord.GetBytes("Yes", "No"));

        var fork = new ResourceFork(new MemoryStream(builder.ToArray(), writable: false));

        Assert.True(fork.TryGetResource("STR ", 128, out var str));
        Assert.Equal("Greetings", new StringRecord(fork.GetResourceData(str)).Value);
        Assert.True(fork.TryGetResource("STR#", 129, out var list));
        Assert.Equal(["Yes", "No"], new StringListRecord(fork.GetResourceData(list)).Values);
    }

    public static TheoryData<string> Samples()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.EnumerateFiles("Samples", "*.res", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetRelativePath("Samples", path));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Samples_StringResources_ReencodeToTheirBytes(string sample)
    {
        using var stream = File.OpenRead(Path.Combine("Samples", sample));
        var fork = new ResourceFork(stream);

        if (fork.Map.Types.TryGetValue("STR ", out var strings))
        {
            // A compressed resource's data is the compressed bytes, which the records don't read.
            foreach (var entry in strings.Where(e => !e.Attributes.HasFlag(ResourceAttributes.Compressed)))
            {
                byte[] data = fork.GetResourceData(entry);
                var record = new StringRecord(data);
                byte[] written = StringRecord.GetBytes(record.Value);
                Assert.Equal(data[..written.Length], written);
            }
        }

        if (fork.Map.Types.TryGetValue("STR#", out var lists))
        {
            foreach (var entry in lists.Where(e => !e.Attributes.HasFlag(ResourceAttributes.Compressed)))
            {
                byte[] data = fork.GetResourceData(entry);
                var record = new StringListRecord(data);
                byte[] written = StringListRecord.GetBytes(record.Values);
                Assert.Equal(data[..written.Length], written);
            }
        }
    }
}
