using System.Buffers.Binary;
using MacTypes;
using ResourceForkReader.Records;

namespace ResourceForkReader.Tests;

public class ResourceForkReaderTests
{
    private static byte[] TwoTypes()
    {
        var builder = new ResourceForkBuilder();
        builder.Add("AAAA", 1, new byte[] { 1, 2, 3 }, "one");
        builder.Add("BBBB", 2, new byte[] { 4, 5 });
        return builder.ToArray();
    }

    private static int MapOffset(byte[] fork) => (int)BinaryPrimitives.ReadUInt32BigEndian(fork.AsSpan(4));

    [Fact]
    public void Types_TypeWithControlCharacter_MatchesItsFourCharacters()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "MacPaint", "Desktop.res")));
        var type = fork.Map.Types.Keys.Single(key => key.ToString() == "\x1fN\u2022t");

        Assert.Equal(type, FourCharCode.FromString("\x1fN\u2022t"));
        Assert.True(fork.Map.Types.ContainsKey("\x1fN\u2022t"));
    }

    [Fact]
    public void Types_TypeListedTwice_HasTheEntriesOfBoth()
    {
        byte[] bytes = TwoTypes();
        int typeList = MapOffset(bytes) + 28;
        "AAAA"u8.CopyTo(bytes.AsSpan(typeList + 2 + 8));

        var fork = new ResourceFork(new MemoryStream(bytes));

        Assert.Single(fork.Map.Types);
        Assert.Equal(new short[] { 1, 2 }, fork.Map.Types["AAAA"].Select(entry => entry.ID));
    }

    [Fact]
    public void GetResourceData_LengthBeyondTheData_Throws()
    {
        byte[] bytes = TwoTypes();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(256), 1000);
        var fork = new ResourceFork(new MemoryStream(bytes));
        var entry = fork.Map.Types["AAAA"][0];

        Assert.Throws<ArgumentException>("entry", () => fork.GetResourceData(entry));
        Assert.Throws<ArgumentException>("entry", () => fork.GetResourceData(entry, new MemoryStream()));
        Assert.Throws<ArgumentException>("entry", () => fork.GetResourceDataLength(entry));
        Assert.Throws<ArgumentException>("fork", () => new ResourceForkBuilder(fork));
    }

    [Fact]
    public void GetResourceData_OffsetBeyondTheData_Throws()
    {
        byte[] bytes = TwoTypes();
        int reference = MapOffset(bytes) + 28 + 2 + 16;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(reference + 4), 0x00FFFFF0);
        var fork = new ResourceFork(new MemoryStream(bytes));

        Assert.Throws<ArgumentException>("entry", () => fork.GetResourceData(fork.Map.Types["AAAA"][0]));
    }

    [Fact]
    public void GetResourceDataLength_IsTheDataLength()
    {
        var fork = new ResourceFork(new MemoryStream(TwoTypes()));

        Assert.Equal(3, fork.GetResourceDataLength(fork.Map.Types["AAAA"][0]));
        Assert.Equal(2, fork.GetResourceDataLength(fork.Map.Types["BBBB"][0]));
    }

    [Fact]
    public void Ctor_MapTooShort_Throws()
    {
        byte[] bytes = TwoTypes();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12), 10);

        Assert.Throws<ArgumentException>("stream", () => new ResourceFork(new MemoryStream(bytes)));
    }

    [Fact]
    public void Ctor_MapOffsetBeyondTheStream_Throws()
    {
        byte[] bytes = TwoTypes();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), (uint)bytes.Length);

        Assert.Throws<ArgumentException>("stream", () => new ResourceFork(new MemoryStream(bytes)));
    }

    [Fact]
    public void Ctor_MapCutShort_ThrowsEndOfStreamException()
    {
        byte[] bytes = TwoTypes();

        Assert.Throws<EndOfStreamException>(() => new ResourceFork(new MemoryStream(bytes[..^1])));
    }

    [Fact]
    public void GetName_NameOffsetBeyondTheMap_Throws()
    {
        byte[] bytes = TwoTypes();
        int reference = MapOffset(bytes) + 28 + 2 + 16;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(reference + 2), 0x1000);
        var fork = new ResourceFork(new MemoryStream(bytes));

        Assert.Throws<ArgumentException>("entry", () => fork.Map.Types["AAAA"][0].GetName(fork));
    }

    [Fact]
    public void GetName_ReadsTheMapInMemory()
    {
        var stream = new MemoryStream(TwoTypes());
        var fork = new ResourceFork(stream);
        stream.Dispose();

        Assert.Equal("one", fork.Map.Types["AAAA"][0].GetName(fork));
        Assert.Equal(string.Empty, fork.Map.Types["BBBB"][0].GetName(fork));
    }

    [Fact]
    public void GetSystemDataAndApplicationData_AreTheBytesBeforeTheData()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine("Samples", "System1.0", "System.res"));
        var fork = new ResourceFork(new MemoryStream(bytes));

        Assert.Equal(bytes[16..128], fork.GetSystemData());
        Assert.Equal(bytes[128..256], fork.GetApplicationData());
    }

    [Fact]
    public void Ctor_StreamNotAtTheStart_ReadsFromItsPosition()
    {
        byte[] fork = TwoTypes();
        var stream = new MemoryStream();
        stream.Write(new byte[100]);
        stream.Write(fork);
        stream.Position = 100;

        var read = new ResourceFork(stream);

        Assert.Equal(new byte[] { 1, 2, 3 }, read.GetResourceData(read.Map.Types["AAAA"][0]));
        Assert.Equal("one", read.Map.Types["AAAA"][0].GetName(read));
        Assert.Equal(fork[16..128], read.GetSystemData());
    }

    [Fact]
    public void NumericFormatRecord_PaddedStrings_EndAtTheFirstNul()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "System6", "System.res")));
        Assert.True(fork.TryGetResource("itl0", 0, out var entry));

        var record = new NumericFormatRecord(fork.GetResourceData(entry));

        Assert.Equal(" AM", record.AMString);
        Assert.Equal(" PM", record.PMString);
    }

    [Fact]
    public void LongDateFormatRecord_SeparatorStrings_EndAtTheFirstNul()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "System6", "System.res")));
        Assert.True(fork.TryGetResource("itl1", 0, out var entry));

        var record = new LongDateFormatRecord(fork.GetResourceData(entry));

        Assert.Equal(["", ", ", " ", ", ", ""], [record.SeparatorString0, record.SeparatorString1, record.SeparatorString2, record.SeparatorString3, record.SeparatorString4]);
    }

    [Fact]
    public void InstallerCreationDateRecord_CreationDate_IsTheStoredTimestamp()
    {
        byte[] data = new byte[MacTimestamp.Size];
        MacTimestamp.FromDateTime(new DateTime(1991, 5, 13, 10, 0, 0)).WriteTo(data);

        var record = new InstallerCreationDateRecord(data);

        Assert.Equal(BinaryPrimitives.ReadUInt32BigEndian(data), record.CreationDate.Value);
        Assert.Equal(new DateTime(1991, 5, 13, 10, 0, 0), record.CreationDate.ToDateTime());
        Assert.Equal(DateTimeKind.Unspecified, record.CreationDate.ToDateTime().Kind);
    }

    [Fact]
    public void ROMOverrideListEntry_ResourceType_IsAFourCharCode()
    {
        var entry = new ROMOverrideListEntry([(byte)'C', (byte)'D', (byte)'E', (byte)'F', 0x00, 0x05]);

        Assert.Equal("CDEF", entry.ResourceType);
        Assert.Equal(5, entry.ResourceID);
    }
}
