using System.Buffers.Binary;
using System.Diagnostics;
using MacOSRoman;

namespace ResourceForkReader;

/// <summary>
/// Represents a single resource entry in a resource fork.
/// </summary>
public readonly struct ResourceListEntry
{
    /// <summary>
    /// The size of a resource list entry in bytes.
    /// </summary>
    public const int Size = 12;

    /// <summary>
    /// The value of <see cref="NameOffset"/> for a resource that has no name.
    /// </summary>
    public const ushort NoName = 0xFFFF;

    /// <summary>
    /// Gets the resource ID.
    /// </summary>
    public short ID { get; }

    /// <summary>
    /// Gets the offset from the beginning of the resource name list to the resource name, or <see cref="NoName"/>.
    /// </summary>
    public ushort NameOffset { get; }

    /// <summary>
    /// Gets the resource attributes (flags such as Protected, Locked, Purgeable, etc.).
    /// </summary>
    public ResourceAttributes Attributes { get; }

    /// <summary>
    /// Gets the offset from the beginning of the resource data section to this resource's data.
    /// </summary>
    public uint DataOffset { get; }

    /// <summary>
    /// Gets the reserved handle to the resource (used by Mac OS at runtime).
    /// </summary>
    public uint ReservedHandle { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResourceListEntry"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A 12-byte span containing the resource list entry data.</param>
    /// <exception cref="ArgumentException">Thrown when data is not exactly 12 bytes.</exception>
    public ResourceListEntry(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size)
        {
            throw new ArgumentException($"Data must be exactly {Size} bytes long.", nameof(data));
        }

        int offset = 0;

        // Resource ID
        ID = BinaryPrimitives.ReadInt16BigEndian(data[offset..]);
        offset += 2;

        // Offset from beginning of resource name list to resource name
        NameOffset = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
        offset += 2;

        // 1 byte: Resource attributes and
        // 3 bytes: Offset from beginning of resource data to data for this resource
        var attributesAndOffset = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
        Attributes = (ResourceAttributes)(attributesAndOffset >> 24);
        DataOffset = attributesAndOffset & 0x00FFFFFF;
        offset += 4;

        // Reserved for handle to resource
        ReservedHandle = BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
        offset += 4;

        Debug.Assert(offset == data.Length, "Did not consume all data for ResourceListEntry.");
    }

    /// <summary>
    /// Gets the name of the resource from the resource fork's map.
    /// </summary>
    /// <param name="fork">The resource fork containing the resource.</param>
    /// <returns>The resource name as a string, or an empty string if the resource has no name.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fork"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the name lies outside the map.</exception>
    public readonly string GetName(ResourceFork fork)
    {
        ArgumentNullException.ThrowIfNull(fork);
        return fork.TryGetNameBytes(this, out var name) ? MacRoman.GetString(name) : string.Empty;
    }
}
