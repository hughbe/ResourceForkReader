using System.Buffers.Binary;
using ResourceForkReader.Utilities;

namespace ResourceForkReader;

/// <summary>
/// Represents the resource map section of a resource fork, containing resource types and entries.
/// </summary>
public readonly struct ResourceForkMap
{
    /// <summary>
    /// The minimum size of a resource fork map in bytes.
    /// </summary>
    public const int MinSize = ResourceForkMapHeader.Size;

    /// <summary>
    /// The value of <see cref="ResourceTypeCount"/> in a map that has no resource types.
    /// </summary>
    public const ushort NoTypes = 0xFFFF;

    /// <summary>
    /// Gets the header of the resource fork map.
    /// </summary>
    public ResourceForkMapHeader Header { get; }

    /// <summary>
    /// Gets the number of resource types in the map minus 1, as the map stores it: <see cref="NoTypes"/> when the map
    /// has no types.
    /// </summary>
    public ushort ResourceTypeCount { get; }

    /// <summary>
    /// Gets each resource type's entries, with the types and each type's entries in the order the map lists them. A
    /// type the map lists twice has the entries of both.
    /// </summary>
    public OrderedDictionary<String4, List<ResourceListEntry>> Types { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResourceForkMap"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A span containing the resource map data (at least <see cref="MinSize"/> bytes).</param>
    /// <exception cref="ArgumentException">Thrown when data is too short or contains invalid offsets.</exception>
    public ResourceForkMap(ReadOnlySpan<byte> data)
    {
        if (data.Length < MinSize)
        {
            throw new ArgumentException($"Data must be at least {MinSize} bytes long.", nameof(data));
        }

        Header = new ResourceForkMapHeader(data[..ResourceForkMapHeader.Size]);

        // The type list starts with the number of types minus 1. Inside Macintosh counts this word as part of the
        // map header, but the type list offset points to it.
        int typeList = Header.ResourceTypeListOffset;
        if (typeList + 2 > data.Length)
        {
            throw new ArgumentException("Resource type list offset is out of bounds.", nameof(data));
        }

        ResourceTypeCount = BinaryPrimitives.ReadUInt16BigEndian(data[typeList..]);
        int typeCount = ResourceTypeCount == NoTypes ? 0 : ResourceTypeCount + 1;
        if (typeList + 2 + typeCount * ResourceTypeListItem.Size > data.Length)
        {
            throw new ArgumentException("Resource type list extends beyond the end of the map data.", nameof(data));
        }

        var types = new OrderedDictionary<String4, List<ResourceListEntry>>(typeCount);
        for (int i = 0; i < typeCount; i++)
        {
            var item = new ResourceTypeListItem(data.Slice(typeList + 2 + i * ResourceTypeListItem.Size, ResourceTypeListItem.Size));
            int references = typeList + item.ResourceListOffset;
            int entryCount = item.ResourceCount + 1;
            if (references + entryCount * ResourceListEntry.Size > data.Length)
            {
                throw new ArgumentException("Resource list extends beyond the end of the map data.", nameof(data));
            }

            if (!types.TryGetValue(item.Type, out var entries))
            {
                entries = new List<ResourceListEntry>(entryCount);
                types.Add(item.Type, entries);
            }

            for (int j = 0; j < entryCount; j++)
            {
                entries.Add(new ResourceListEntry(data.Slice(references + j * ResourceListEntry.Size, ResourceListEntry.Size)));
            }
        }

        Types = types;
    }
}
