using System.Buffers.Binary;
using MacOSRoman;
using ResourceForkReader.Utilities;

namespace ResourceForkReader.Tests;

public class ResourceForkBuilderTests
{
    public static TheoryData<string> AllSamples()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.EnumerateFiles("Samples", "*.res", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetRelativePath("Samples", path));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void RoundTrip_KeepsEveryResource(string sample)
    {
        byte[] source = File.ReadAllBytes(Path.Combine("Samples", sample));
        var fork = new ResourceFork(new MemoryStream(source, writable: false));

        byte[] written = new ResourceForkBuilder(fork).ToArray();
        var copy = new ResourceFork(new MemoryStream(written, writable: false));

        Assert.Equal(Pad(fork.GetSystemData(), ResourceFork.SystemDataSize), copy.GetSystemData());
        Assert.Equal(Pad(fork.GetApplicationData(), ResourceFork.ApplicationDataSize), copy.GetApplicationData());
        Assert.Equal(fork.Map.Header.Attributes, copy.Map.Header.Attributes);
        Assert.Equal(fork.Map.Types.Keys, copy.Map.Types.Keys);
        foreach (var (type, entries) in fork.Map.Types)
        {
            var copied = copy.Map.Types[type];
            Assert.Equal(entries.Count, copied.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                Assert.Equal(entries[i].ID, copied[i].ID);
                Assert.Equal(entries[i].Attributes, copied[i].Attributes);
                Assert.Equal(fork.TryGetNameBytes(entries[i], out var name), copy.TryGetNameBytes(copied[i], out var copiedName));
                Assert.True(name.SequenceEqual(copiedName));
                Assert.Equal(fork.GetResourceData(entries[i]), copy.GetResourceData(copied[i]));
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void RoundTrip_ForkInTheResourceManagersLayout_IsUnchanged(string sample)
    {
        byte[] source = File.ReadAllBytes(Path.Combine("Samples", sample));
        if (StandardLayout(source) is not { } expected)
        {
            return;
        }

        var fork = new ResourceFork(new MemoryStream(source, writable: false));
        Assert.Equal(expected, new ResourceForkBuilder(fork).ToArray());
    }

    [Fact]
    public void RoundTrip_MostSamplesAreInTheResourceManagersLayout()
    {
        int standard = 0;
        foreach (string sample in AllSamples())
        {
            if (StandardLayout(File.ReadAllBytes(Path.Combine("Samples", sample))) is not null)
            {
                standard++;
            }
        }

        Assert.True(standard >= 300, $"Only {standard} samples are in the Resource Manager's layout.");
    }

    // The fork as the builder should write it, if it is laid out as the Resource Manager writes a fork: the data
    // without gaps from offset 256, in the order of its offsets; the map straight after, with a copy of the header,
    // its reference lists after the type list and its names in the order of the references, ending at the last name.
    // The builder writes the map's handles and file reference number as zero, so they are cleared here.
    private static byte[]? StandardLayout(byte[] source)
    {
        uint dataOffset = BinaryPrimitives.ReadUInt32BigEndian(source);
        uint mapOffset = BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(4));
        uint dataLength = BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(8));
        uint mapLength = BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(12));
        if (dataOffset != 256 || mapOffset != dataOffset + dataLength || mapOffset + mapLength != source.Length)
        {
            return null;
        }

        var expected = (byte[])source.Clone();
        var map = expected.AsSpan((int)mapOffset);
        if (!map[..16].SequenceEqual(source.AsSpan(0, 16)))
        {
            return null;
        }

        map[16..22].Clear();
        int typeList = BinaryPrimitives.ReadUInt16BigEndian(map[24..]);
        int nameList = BinaryPrimitives.ReadUInt16BigEndian(map[26..]);
        ushort count = BinaryPrimitives.ReadUInt16BigEndian(map[typeList..]);
        int types = count == 0xFFFF ? 0 : count + 1;
        int reference = 2 + types * 8;
        var offsets = new List<int>();
        int name = 0;
        for (int i = 0; i < types; i++)
        {
            var item = map.Slice(typeList + 2 + i * 8, 8);
            if (BinaryPrimitives.ReadUInt16BigEndian(item[6..]) != reference)
            {
                return null;
            }

            int resources = BinaryPrimitives.ReadUInt16BigEndian(item[4..]) + 1;
            for (int j = 0; j < resources; j++)
            {
                var entry = map.Slice(typeList + reference, 12);
                ushort nameOffset = BinaryPrimitives.ReadUInt16BigEndian(entry[2..]);
                if (nameOffset != 0xFFFF)
                {
                    if (nameOffset != name)
                    {
                        return null;
                    }

                    name += 1 + map[nameList + nameOffset];
                }

                offsets.Add((int)(BinaryPrimitives.ReadUInt32BigEndian(entry[4..]) & 0xFFFFFF));
                entry[8..].Clear();
                reference += 12;
            }
        }

        if (typeList + reference != nameList || nameList + name != mapLength)
        {
            return null;
        }

        int next = 0;
        foreach (int offset in offsets.Distinct().Order())
        {
            if (offset != next)
            {
                return null;
            }

            next += 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(source.AsSpan(256 + offset));
        }

        return next == dataLength ? expected : null;
    }

    private static byte[] Pad(byte[] data, int size)
    {
        var padded = new byte[size];
        data.CopyTo(padded, 0);
        return padded;
    }

    [Fact]
    public void RoundTrip_SharedData_StaysShared()
    {
        byte[] source = File.ReadAllBytes(Path.Combine("Samples", "Disk Write", "Sample Memo.res"));
        var fork = new ResourceFork(new MemoryStream(source, writable: false));
        var copy = new ResourceFork(new MemoryStream(new ResourceForkBuilder(fork).ToArray(), writable: false));

        var offsets = fork.Map.Types.Values.SelectMany(entries => entries).Select(entry => entry.DataOffset).ToList();
        var copiedOffsets = copy.Map.Types.Values.SelectMany(entries => entries).Select(entry => entry.DataOffset).ToList();
        Assert.True(offsets.Distinct().Count() < offsets.Count);
        Assert.Equal(offsets.Distinct().Count(), copiedOffsets.Distinct().Count());
    }

    [Fact]
    public void Empty_WritesAForkWithNoTypes()
    {
        var builder = new ResourceForkBuilder();
        byte[] written = builder.ToArray();

        Assert.Equal(286, written.Length);
        Assert.Equal(written.Length, builder.GetLength());
        var fork = new ResourceFork(new MemoryStream(written));
        Assert.Equal(ResourceForkMap.NoTypes, fork.Map.ResourceTypeCount);
        Assert.Empty(fork.Map.Types);
        Assert.Equal(File.ReadAllBytes(Path.Combine("Samples", "MacPaint", "Icon.res")).AsSpan(0, 16).ToArray(), written[..16]);
    }

    [Fact]
    public void Add_WritesTypesAndResourcesInOrder()
    {
        var builder = new ResourceForkBuilder();
        builder.Add("STR ", 128, "\x05Hello"u8.ToArray(), "Greeting", ResourceAttributes.Purgeable);
        builder.Add("ICON", 1, new byte[128]);
        builder.Add("STR ", 129, "\x00"u8.ToArray(), name: "");
        builder.Add("STR ", -1, ReadOnlyMemory<byte>.Empty);

        var fork = new ResourceFork(new MemoryStream(builder.ToArray()));

        Assert.Equal(new[] { "STR ", "ICON" }, fork.Map.Types.Keys.Select(type => type.ToString()));
        var strings = fork.Map.Types["STR "];
        Assert.Equal(new[] { 128, 129, -1 }, strings.Select(entry => (int)entry.ID));
        Assert.Equal("Greeting", strings[0].GetName(fork));
        Assert.Equal(ResourceAttributes.Purgeable, strings[0].Attributes);
        Assert.Equal("\x05Hello"u8.ToArray(), fork.GetResourceData(strings[0]));
        Assert.True(fork.TryGetNameBytes(strings[1], out var empty));
        Assert.True(empty.IsEmpty);
        Assert.False(fork.TryGetNameBytes(strings[2], out _));
        Assert.Empty(fork.GetResourceData(strings[2]));
        Assert.Equal(new byte[128], fork.GetResourceData(fork.Map.Types["ICON"][0]));
    }

    [Fact]
    public void Add_ExistingTypeAndId_Throws()
    {
        var builder = new ResourceForkBuilder();
        builder.Add("STR ", 1, new byte[1]);

        Assert.Throws<ArgumentException>("id", () => builder.Add("STR ", 1, new byte[1]));
        Assert.Equal(1, builder.Count);
    }

    [Fact]
    public void Add_NameTooLongOrNotMacRoman_Throws()
    {
        var builder = new ResourceForkBuilder();

        Assert.Throws<ArgumentException>("name", () => builder.Add("STR ", 1, new byte[1], new string('a', 256)));
        Assert.Throws<ArgumentException>("name", () => builder.Add("STR ", 1, new byte[1], "\u4E00"));
        builder.Add("STR ", 1, new byte[1], new string('a', 255));
    }

    [Fact]
    public void Name_NonAsciiCharacters_AreStoredInMacRoman()
    {
        var builder = new ResourceForkBuilder();
        var resource = builder.Add("STR ", 1, new byte[1], "Caf\u00E9 \u2122");

        Assert.Equal(MacRoman.GetBytes("Caf\u00E9 \u2122"), resource.NameBytes.ToArray());
        var fork = new ResourceFork(new MemoryStream(builder.ToArray()));
        Assert.Equal("Caf\u00E9 \u2122", fork.Map.Types["STR "][0].GetName(fork));
    }

    [Fact]
    public void Remove_RemovesTheResourceAndAnEmptyType()
    {
        var builder = new ResourceForkBuilder();
        builder.Add("STR ", 1, new byte[1]);
        builder.Add("ICON", 1, new byte[1]);
        builder.Add("ICON", 2, new byte[1]);

        Assert.True(builder.Remove("STR ", 1));
        Assert.False(builder.Remove("STR ", 1));
        Assert.True(builder.Remove("ICON", 1));
        Assert.False(builder.Remove("ICON", 1));

        Assert.Equal(new[] { "ICON" }, builder.Types.Select(type => type.ToString()));
        var fork = new ResourceFork(new MemoryStream(builder.ToArray()));
        Assert.Equal(new[] { 2 }, fork.Map.Types["ICON"].Select(entry => (int)entry.ID));
    }

    [Fact]
    public void Data_ChangedResource_KeepsItsPlaceAndOthersAreUnchanged()
    {
        byte[] source = File.ReadAllBytes(Path.Combine("Samples", "System1.0", "System.res"));
        var fork = new ResourceFork(new MemoryStream(source, writable: false));
        var builder = new ResourceForkBuilder(fork);
        var first = builder.Resources.MinBy(resource => fork.Map.Types[resource.Type].First(entry => entry.ID == resource.ID).DataOffset)!;
        byte[] replacement = [1, 2, 3, 4, 5, 6, 7];

        builder.TryGetResource(first.Type, first.ID, out var resource);
        resource!.Data = replacement;
        var added = builder.Add("TEST", 0, new byte[] { 9 });
        var copy = new ResourceFork(new MemoryStream(builder.ToArray()));

        Assert.True(copy.TryGetResource(first.Type, first.ID, out var changed));
        Assert.Equal(0u, changed.DataOffset);
        Assert.Equal(replacement, copy.GetResourceData(changed));
        Assert.True(copy.TryGetResource("TEST", 0, out var last));
        Assert.Equal(copy.Header.DataLength - 5, last.DataOffset);
        foreach (var (type, entries) in fork.Map.Types)
        {
            foreach (var entry in entries)
            {
                if (type != first.Type || entry.ID != first.ID)
                {
                    Assert.True(copy.TryGetResource(type, entry.ID, out var copied));
                    Assert.Equal(fork.GetResourceData(entry), copy.GetResourceData(copied));
                }
            }
        }
    }

    [Fact]
    public void WriteTo_StreamAndSpan_MatchToArray()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "Microsoft Excel.res")));
        var builder = new ResourceForkBuilder(fork);
        byte[] expected = builder.ToArray();

        var stream = new MemoryStream();
        stream.WriteByte(0xAA);
        builder.WriteTo(stream);
        Assert.Equal(expected, stream.ToArray()[1..]);

        var span = new byte[expected.Length + 10];
        Assert.Equal(expected.Length, builder.WriteTo(span));
        Assert.Equal(expected, span[..expected.Length]);
        Assert.Throws<ArgumentException>("destination", () => builder.WriteTo(new byte[expected.Length - 1]));
    }

    [Fact]
    public void WriteTo_DataBeyondThreeByteOffsets_Throws()
    {
        var builder = new ResourceForkBuilder();
        var large = new byte[0x1000000];
        builder.Add("DATA", 1, large);
        builder.Add("DATA", 2, new byte[1]);

        Assert.Throws<InvalidOperationException>(() => builder.ToArray());
        Assert.True(builder.Remove("DATA", 2));
        Assert.Equal(ResourceFork.StandardDataOffset + 4 + large.Length + 28 + 2 + 8 + 12, builder.GetLength());
    }

    [Fact]
    public void SystemAndApplicationData_AreWritten()
    {
        var builder = new ResourceForkBuilder();
        builder.SystemData[0] = 0x12;
        builder.ApplicationData[127] = 0x34;

        var fork = new ResourceFork(new MemoryStream(builder.ToArray()));

        Assert.Equal(0x12, fork.GetSystemData()[0]);
        Assert.Equal(0x34, fork.GetApplicationData()[127]);
    }

    [Fact]
    public void TryGetResource_DuplicateIds_FindsTheFirst()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "Disk Write", "About MacWrite.res")));
        var entries = fork.Map.Types["STR "];

        Assert.True(fork.TryGetResource("STR ", 800, out var entry));
        Assert.Equal(entries.First(e => e.ID == 800).DataOffset, entry.DataOffset);
        Assert.False(fork.TryGetResource("STR ", 1, out _));
        Assert.False(fork.TryGetResource("NONE", 800, out _));

        var builder = new ResourceForkBuilder(fork);
        Assert.Equal(2, builder.GetResources("STR ").Count(resource => resource.ID == 800));
        Assert.True(builder.TryGetResource("STR ", 800, out var first));
        Assert.Same(builder.GetResources("STR ")[0], first);
    }
}
