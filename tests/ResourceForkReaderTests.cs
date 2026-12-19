using System.Buffers.Binary;
using ResourceForkReader.Utilities;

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
    public void String4_FromString_EncodesMacRoman()
    {
        var fork = new ResourceFork(File.OpenRead(Path.Combine("Samples", "MacPaint", "Desktop.res")));
        var type = fork.Map.Types.Keys.Single(key => key.ToString() == "\x1fN\u2022t");

        Assert.Equal(type, String4.FromString("\x1fN\u2022t"));
        Assert.True(fork.Map.Types.ContainsKey("\x1fN\u2022t"));
        Assert.Throws<ArgumentException>("value", () => String4.FromString("\u4E00"));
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
}
