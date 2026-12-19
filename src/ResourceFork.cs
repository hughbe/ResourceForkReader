using System.Buffers.Binary;
using ResourceForkReader.Utilities;

namespace ResourceForkReader;

/// <summary>
/// Represents a classic Macintosh resource fork and provides methods for reading resource data.
/// </summary>
public class ResourceFork
{
    /// <summary>
    /// The size in bytes of the area after the header that is reserved for the system.
    /// </summary>
    public const int SystemDataSize = 112;

    /// <summary>
    /// The size in bytes of the area after the system data that is available to the application.
    /// </summary>
    public const int ApplicationDataSize = 128;

    /// <summary>
    /// The offset of the resource data from the start of a fork that has the header, the system data and the
    /// application data before it, as the Resource Manager writes it.
    /// </summary>
    public const int StandardDataOffset = ResourceForkHeader.Size + SystemDataSize + ApplicationDataSize;

    // The 4-byte length before each resource's data.
    internal const int DataLengthSize = 4;

    private readonly Stream _stream;
    private readonly long _baseOffset;
    private readonly long _length;

    // The resource map, kept so that names are read without going back to the stream.
    private readonly byte[] _map;

    /// <summary>
    /// Gets the resource fork header containing offsets and lengths for data and map sections.
    /// </summary>
    public ResourceForkHeader Header { get; }

    /// <summary>
    /// Gets the resource fork map containing resource types and entries.
    /// </summary>
    public ResourceForkMap Map { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResourceFork"/> class by reading from a stream.
    /// </summary>
    /// <param name="stream">A seekable and readable stream containing resource fork data, positioned at the start of
    /// the fork.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="stream"/> is not seekable or readable, or when
    /// the header or the map is not valid.</exception>
    /// <exception cref="EndOfStreamException">Thrown when the stream ends before the end of the header or the map.</exception>
    public ResourceFork(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanRead)
        {
            throw new ArgumentException("Stream must be seekable and readable.", nameof(stream));
        }

        _stream = stream;
        _baseOffset = stream.Position;
        _length = stream.Length - _baseOffset;

        Span<byte> headerData = stackalloc byte[ResourceForkHeader.Size];
        _stream.ReadExactly(headerData);
        Header = new ResourceForkHeader(headerData);

        if (Header.MapOffset >= _length)
        {
            throw new ArgumentException("Resource fork map offset is out of bounds.", nameof(stream));
        }

        if (Header.MapLength < ResourceForkMap.MinSize || Header.MapLength > Array.MaxLength)
        {
            throw new ArgumentException("Resource fork map length is not valid.", nameof(stream));
        }

        _map = new byte[Header.MapLength];
        _stream.Seek(_baseOffset + Header.MapOffset, SeekOrigin.Begin);
        _stream.ReadExactly(_map);
        Map = new ResourceForkMap(_map);
    }

    /// <summary>
    /// Reads the area after the header that is reserved for the system: up to <see cref="SystemDataSize"/> bytes,
    /// fewer if the resource data or the map starts sooner.
    /// </summary>
    /// <returns>The bytes of the system data.</returns>
    public byte[] GetSystemData() => ReadBeforeData(ResourceForkHeader.Size, SystemDataSize);

    /// <summary>
    /// Reads the area after the system data that is available to the application: up to
    /// <see cref="ApplicationDataSize"/> bytes, fewer if the resource data or the map starts sooner.
    /// </summary>
    /// <returns>The bytes of the application data.</returns>
    public byte[] GetApplicationData() => ReadBeforeData(ResourceForkHeader.Size + SystemDataSize, ApplicationDataSize);

    private byte[] ReadBeforeData(int offset, int size)
    {
        long end = Math.Min(Math.Min(Header.DataOffset, Header.MapOffset), _length);
        int length = (int)Math.Clamp(end - offset, 0, size);
        var data = new byte[length];
        if (length > 0)
        {
            _stream.Seek(_baseOffset + offset, SeekOrigin.Begin);
            _stream.ReadExactly(data);
        }

        return data;
    }

    /// <summary>
    /// Finds the first resource of the given type and ID, in the order the map lists them, as the Resource Manager
    /// finds it.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <param name="id">The resource ID.</param>
    /// <param name="entry">The resource's entry, if the fork has one.</param>
    /// <returns><see langword="true"/> if the fork has the resource; otherwise, <see langword="false"/>.</returns>
    public bool TryGetResource(String4 type, short id, out ResourceListEntry entry)
    {
        if (Map.Types.TryGetValue(type, out var entries))
        {
            foreach (var candidate in entries)
            {
                if (candidate.ID == id)
                {
                    entry = candidate;
                    return true;
                }
            }
        }

        entry = default;
        return false;
    }

    /// <summary>
    /// Gets the length of a resource's data.
    /// </summary>
    /// <param name="entry">The resource list entry.</param>
    /// <returns>The length of the resource's data in bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the data lies outside the fork's data.</exception>
    public int GetResourceDataLength(ResourceListEntry entry) => LocateData(entry, out _);

    /// <summary>
    /// Reads the resource data for a given resource entry and returns it as a byte array.
    /// </summary>
    /// <param name="entry">The resource list entry to read data for.</param>
    /// <returns>A byte array containing the resource data.</returns>
    /// <exception cref="ArgumentException">Thrown when the data lies outside the fork's data.</exception>
    public byte[] GetResourceData(ResourceListEntry entry)
    {
        var data = new byte[LocateData(entry, out long position)];
        _stream.Seek(position, SeekOrigin.Begin);
        _stream.ReadExactly(data);
        return data;
    }

    /// <summary>
    /// Reads the resource data for a given resource entry and writes it to the specified output stream.
    /// </summary>
    /// <param name="entry">The resource list entry to read data for.</param>
    /// <param name="outputStream">The stream to write the resource data to.</param>
    /// <returns>The number of bytes written to the output stream.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outputStream"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the data lies outside the fork's data.</exception>
    public int GetResourceData(ResourceListEntry entry, Stream outputStream)
    {
        ArgumentNullException.ThrowIfNull(outputStream);

        int length = LocateData(entry, out long position);
        _stream.Seek(position, SeekOrigin.Begin);

        const int BufferSize = 4096;
        Span<byte> buffer = stackalloc byte[BufferSize];
        int remaining = length;
        while (remaining > 0)
        {
            var chunk = buffer[..Math.Min(remaining, BufferSize)];
            _stream.ReadExactly(chunk);
            outputStream.Write(chunk);
            remaining -= chunk.Length;
        }

        return length;
    }

    /// <summary>
    /// Gets the bytes of a resource's name, without its length byte.
    /// </summary>
    /// <param name="entry">The resource list entry.</param>
    /// <param name="name">The name's bytes, in Mac OS Roman; empty when the resource has no name.</param>
    /// <returns><see langword="true"/> if the resource has a name; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when the name lies outside the map.</exception>
    public bool TryGetNameBytes(ResourceListEntry entry, out ReadOnlySpan<byte> name)
    {
        if (entry.NameOffset == ResourceListEntry.NoName)
        {
            name = default;
            return false;
        }

        int offset = Map.Header.ResourceNameListOffset + entry.NameOffset;
        if (offset >= _map.Length || offset + 1 + _map[offset] > _map.Length)
        {
            throw new ArgumentException("Resource name offset is out of bounds.", nameof(entry));
        }

        name = _map.AsSpan(offset + 1, _map[offset]);
        return true;
    }

    // Reads the length before a resource's data and checks that the data lies inside the fork's data. Returns the
    // length; position is where the data starts in the stream.
    private int LocateData(ResourceListEntry entry, out long position)
    {
        long offset = (long)Header.DataOffset + entry.DataOffset;
        long remaining = DataEnd - offset - DataLengthSize;
        if (remaining < 0)
        {
            throw new ArgumentException("Resource data offset is out of bounds.", nameof(entry));
        }

        _stream.Seek(_baseOffset + offset, SeekOrigin.Begin);
        Span<byte> lengthData = stackalloc byte[DataLengthSize];
        _stream.ReadExactly(lengthData);
        uint length = BinaryPrimitives.ReadUInt32BigEndian(lengthData);
        if (length > remaining)
        {
            throw new ArgumentException("Resource data extends beyond the fork's data.", nameof(entry));
        }

        position = _baseOffset + offset + DataLengthSize;
        return (int)length;
    }

    // The end of the resource data, from the start of the fork: the header's end of the data, or the end of the
    // stream if that comes first.
    private long DataEnd => Math.Min((long)Header.DataOffset + Header.DataLength, _length);

    // Reads the whole data section, for the builder: the bytes from the header's data offset to the end of the data.
    internal byte[] ReadDataSection()
    {
        var data = new byte[Math.Max(0, DataEnd - Header.DataOffset)];
        _stream.Seek(_baseOffset + Header.DataOffset, SeekOrigin.Begin);
        _stream.ReadExactly(data);
        return data;
    }
}
