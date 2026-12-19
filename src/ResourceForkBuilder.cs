using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using ResourceForkReader.Utilities;

namespace ResourceForkReader;

/// <summary>
/// Builds a resource fork: start from an empty fork or a copy of an existing one, add, change and remove resources,
/// then write the fork.
/// </summary>
/// <remarks>
/// The fork is written as the Resource Manager lays it out: the header, the system and application data, the
/// resource data, then the map, with its copy of the header, the type list, the reference lists and the names, each
/// in the order of the types and their resources. Resources read from a fork keep the order of their data, and a
/// resource added later has its data after theirs. The map's handles and file reference number, which the Resource
/// Manager fills in when it opens the fork, are written as zero.
/// </remarks>
public sealed class ResourceForkBuilder
{
    // The largest offset of a resource's data from the start of the data: the offset has 3 bytes.
    private const int MaxDataOffset = 0xFFFFFF;

    // The largest offset in the map's type list and name list: offsets have 2 bytes.
    private const int MaxMapOffset = ushort.MaxValue;

    // The most resources one type can have: the type list stores the count minus 1 in 2 bytes.
    private const int MaxResourcesPerType = ushort.MaxValue + 1;

    // The map header, then the word with the number of types minus 1.
    private const int TypeListOffset = ResourceForkMapHeader.Size;
    private const int TypeListHeaderSize = 2;

    private readonly OrderedDictionary<String4, List<ResourceForkBuilderEntry>> _types = [];

    // The data of resources added after the fork was read goes after the fork's own data, in the order they were added.
    private long _nextDataOrder = 1L << 32;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResourceForkBuilder"/> class with no resources.
    /// </summary>
    public ResourceForkBuilder()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ResourceForkBuilder"/> class with a copy of an existing fork's
    /// resources, system data, application data and map attributes.
    /// </summary>
    /// <param name="fork">The fork to copy.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fork"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when a resource's data or name lies outside the fork.</exception>
    public ResourceForkBuilder(ResourceFork fork)
    {
        ArgumentNullException.ThrowIfNull(fork);

        fork.GetSystemData().CopyTo(SystemData, 0);
        fork.GetApplicationData().CopyTo(ApplicationData, 0);
        MapAttributes = fork.Map.Header.Attributes;

        // One array holds all the data; each resource's data is a slice of it.
        byte[] data = fork.ReadDataSection();
        foreach (var (type, entries) in fork.Map.Types)
        {
            var resources = new List<ResourceForkBuilderEntry>(entries.Count);
            foreach (var entry in entries)
            {
                int offset = (int)entry.DataOffset;
                if (offset > data.Length - ResourceFork.DataLengthSize)
                {
                    throw new ArgumentException("Resource data offset is out of bounds.", nameof(fork));
                }

                uint length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
                if (length > data.Length - offset - ResourceFork.DataLengthSize)
                {
                    throw new ArgumentException("Resource data extends beyond the fork's data.", nameof(fork));
                }

                byte[]? name = fork.TryGetNameBytes(entry, out var nameBytes) ? nameBytes.ToArray() : null;
                var resourceData = data.AsMemory(offset + ResourceFork.DataLengthSize, (int)length);
                resources.Add(new ResourceForkBuilderEntry(type, entry.ID, resourceData, name, entry.Attributes, dataOrder: offset, sourceOffset: offset));
            }

            _types.Add(type, resources);
        }
    }

    /// <summary>
    /// Gets the area after the header that is reserved for the system, <see cref="ResourceFork.SystemDataSize"/>
    /// bytes. Change its bytes to change what is written.
    /// </summary>
    public byte[] SystemData { get; } = new byte[ResourceFork.SystemDataSize];

    /// <summary>
    /// Gets the area after the system data that is available to the application,
    /// <see cref="ResourceFork.ApplicationDataSize"/> bytes. Change its bytes to change what is written.
    /// </summary>
    public byte[] ApplicationData { get; } = new byte[ResourceFork.ApplicationDataSize];

    /// <summary>
    /// Gets or sets the resource map's attributes.
    /// </summary>
    public ushort MapAttributes { get; set; }

    /// <summary>
    /// Gets the number of resources.
    /// </summary>
    public int Count
    {
        get
        {
            int count = 0;
            foreach (var resources in _types.Values)
            {
                count += resources.Count;
            }

            return count;
        }
    }

    /// <summary>
    /// Gets the resource types, in the order the map will list them.
    /// </summary>
    public IEnumerable<String4> Types => _types.Keys;

    /// <summary>
    /// Gets every resource, in the order the map will list them.
    /// </summary>
    public IEnumerable<ResourceForkBuilderEntry> Resources
    {
        get
        {
            foreach (var resources in _types.Values)
            {
                foreach (var resource in resources)
                {
                    yield return resource;
                }
            }
        }
    }

    /// <summary>
    /// Gets the resources of one type, in the order the map will list them.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <returns>The resources; empty when there are none of this type.</returns>
    public IReadOnlyList<ResourceForkBuilderEntry> GetResources(String4 type)
        => _types.TryGetValue(type, out var resources) ? resources : [];

    /// <summary>
    /// Finds the first resource of the given type and ID, in the order the map will list them.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <param name="id">The resource ID.</param>
    /// <param name="resource">The resource, if there is one.</param>
    /// <returns><see langword="true"/> if there is such a resource; otherwise, <see langword="false"/>.</returns>
    public bool TryGetResource(String4 type, short id, [NotNullWhen(true)] out ResourceForkBuilderEntry? resource)
    {
        if (_types.TryGetValue(type, out var resources))
        {
            foreach (var candidate in resources)
            {
                if (candidate.ID == id)
                {
                    resource = candidate;
                    return true;
                }
            }
        }

        resource = null;
        return false;
    }

    /// <summary>
    /// Adds a resource. Its type goes after the existing types if it is new, and the resource after the existing
    /// resources of its type.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <param name="id">The resource ID.</param>
    /// <param name="data">The resource data. The builder keeps this memory rather than a copy.</param>
    /// <param name="name">The resource name, or <see langword="null"/> for no name.</param>
    /// <param name="attributes">The resource attributes.</param>
    /// <returns>The new resource.</returns>
    /// <exception cref="ArgumentException">Thrown when there is already a resource with this type and ID, or the name
    /// is not valid.</exception>
    public ResourceForkBuilderEntry Add(String4 type, short id, ReadOnlyMemory<byte> data, string? name = null, ResourceAttributes attributes = ResourceAttributes.None)
    {
        if (TryGetResource(type, id, out _))
        {
            throw new ArgumentException($"There is already a resource '{type}' {id}.", nameof(id));
        }

        var resource = new ResourceForkBuilderEntry(type, id, data, ResourceForkBuilderEntry.EncodeName(name), attributes, _nextDataOrder++, sourceOffset: -1);
        if (!_types.TryGetValue(type, out var resources))
        {
            resources = [];
            _types.Add(type, resources);
        }

        resources.Add(resource);
        return resource;
    }

    /// <summary>
    /// Removes the first resource of the given type and ID, in the order the map lists them. A type left with no
    /// resources is removed too.
    /// </summary>
    /// <param name="type">The resource type.</param>
    /// <param name="id">The resource ID.</param>
    /// <returns><see langword="true"/> if a resource was removed; otherwise, <see langword="false"/>.</returns>
    public bool Remove(String4 type, short id)
    {
        if (!_types.TryGetValue(type, out var resources))
        {
            return false;
        }

        int index = resources.FindIndex(resource => resource.ID == id);
        if (index < 0)
        {
            return false;
        }

        resources.RemoveAt(index);
        if (resources.Count == 0)
        {
            _types.Remove(type);
        }

        return true;
    }

    /// <summary>
    /// Gets the length in bytes of the fork that <see cref="WriteTo(Span{byte})"/> writes.
    /// </summary>
    /// <returns>The length of the fork.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the resources don't fit in a resource fork.</exception>
    public int GetLength() => Lay().Length;

    /// <summary>
    /// Writes the fork to a new array.
    /// </summary>
    /// <returns>The fork's bytes.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the resources don't fit in a resource fork.</exception>
    public byte[] ToArray()
    {
        var layout = Lay();
        var bytes = GC.AllocateUninitializedArray<byte>(layout.Length);
        Write(layout, bytes);
        return bytes;
    }

    /// <summary>
    /// Writes the fork to a span.
    /// </summary>
    /// <param name="destination">The span to write to.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="destination"/> is too short.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the resources don't fit in a resource fork.</exception>
    public int WriteTo(Span<byte> destination)
    {
        var layout = Lay();
        if (destination.Length < layout.Length)
        {
            throw new ArgumentException($"The destination needs {layout.Length} bytes.", nameof(destination));
        }

        Write(layout, destination[..layout.Length]);
        return layout.Length;
    }

    /// <summary>
    /// Writes the fork to a stream, at its current position.
    /// </summary>
    /// <param name="stream">The stream to write to.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the resources don't fit in a resource fork.</exception>
    public void WriteTo(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var layout = Lay();

        Span<byte> start = stackalloc byte[ResourceFork.StandardDataOffset];
        WriteStart(layout, start);
        stream.Write(start);

        Span<byte> length = stackalloc byte[ResourceFork.DataLengthSize];
        foreach (var resource in layout.DataOrder)
        {
            if (resource is not null)
            {
                BinaryPrimitives.WriteInt32BigEndian(length, resource.Data.Length);
                stream.Write(length);
                stream.Write(resource.Data.Span);
            }
        }

        byte[] map = ArrayPool<byte>.Shared.Rent(layout.MapLength);
        try
        {
            WriteMap(layout, map.AsSpan(0, layout.MapLength));
            stream.Write(map, 0, layout.MapLength);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(map);
        }
    }

    // Where everything goes. DataOrder lists the resources in the order of their data, with null in place of a
    // resource that shares the data before it.
    private sealed record Layout(ResourceForkBuilderEntry?[] DataOrder, int TypeCount, int ResourceCount, int DataLength, int NameListLength, int MapLength)
    {
        public int Length => ResourceFork.StandardDataOffset + DataLength + MapLength;
    }

    private Layout Lay()
    {
        int resourceCount = 0;
        int nameListLength = 0;
        foreach (var (type, resources) in _types)
        {
            if (resources.Count > MaxResourcesPerType)
            {
                throw new InvalidOperationException($"Type '{type}' has more than {MaxResourcesPerType} resources.");
            }

            foreach (var resource in resources)
            {
                if (resource.HasName)
                {
                    if (nameListLength >= ResourceListEntry.NoName)
                    {
                        throw new InvalidOperationException("The resource names don't fit in the map.");
                    }

                    nameListLength += 1 + resource.NameBytes.Length;
                }
            }

            resourceCount += resources.Count;
        }

        int typeCount = _types.Count;
        int nameListOffset = TypeListOffset + TypeListHeaderSize + typeCount * ResourceTypeListItem.Size + resourceCount * ResourceListEntry.Size;
        if (nameListOffset > MaxMapOffset)
        {
            throw new InvalidOperationException("The resources don't fit in the map.");
        }

        // The resources in the order of their data: by where their data was, or the order they were added, then by
        // their place in the map. Resources that shared their data in the fork they were read from still share it.
        var order = new ResourceForkBuilderEntry[resourceCount];
        int index = 0;
        foreach (var resources in _types.Values)
        {
            resources.CopyTo(order, index);
            index += resources.Count;
        }

        var keys = new (long DataOrder, int Index)[resourceCount];
        for (int i = 0; i < resourceCount; i++)
        {
            keys[i] = (order[i].DataOrder, i);
        }

        Array.Sort(keys, order);

        var dataOrder = new ResourceForkBuilderEntry?[resourceCount];
        long dataLength = 0;
        ResourceForkBuilderEntry? lastShared = null;
        for (int i = 0; i < resourceCount; i++)
        {
            var resource = order[i];
            if (resource.SourceOffset >= 0 && lastShared?.SourceOffset == resource.SourceOffset)
            {
                resource.WriteOffset = lastShared.WriteOffset;
                continue;
            }

            if (dataLength > MaxDataOffset)
            {
                throw new InvalidOperationException("The resource data doesn't fit in a resource fork.");
            }

            resource.WriteOffset = (int)dataLength;
            dataLength += ResourceFork.DataLengthSize + resource.Data.Length;
            dataOrder[i] = resource;
            if (resource.SourceOffset >= 0)
            {
                lastShared = resource;
            }
        }

        long mapLength = nameListOffset + nameListLength;
        if (ResourceFork.StandardDataOffset + dataLength + mapLength > Array.MaxLength)
        {
            throw new InvalidOperationException("The fork is too large to write.");
        }

        return new Layout(dataOrder, typeCount, resourceCount, (int)dataLength, nameListLength, (int)mapLength);
    }

    private void Write(Layout layout, Span<byte> destination)
    {
        WriteStart(layout, destination);

        var data = destination[ResourceFork.StandardDataOffset..];
        int offset = 0;
        foreach (var resource in layout.DataOrder)
        {
            if (resource is not null)
            {
                BinaryPrimitives.WriteInt32BigEndian(data[offset..], resource.Data.Length);
                offset += ResourceFork.DataLengthSize;
                resource.Data.Span.CopyTo(data[offset..]);
                offset += resource.Data.Length;
            }
        }

        WriteMap(layout, data.Slice(layout.DataLength, layout.MapLength));
    }

    // The header, the system data and the application data.
    private void WriteStart(Layout layout, Span<byte> destination)
    {
        WriteHeader(layout, destination);
        SystemData.CopyTo(destination[ResourceForkHeader.Size..]);
        ApplicationData.CopyTo(destination[(ResourceForkHeader.Size + ResourceFork.SystemDataSize)..]);
    }

    private static void WriteHeader(Layout layout, Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination, ResourceFork.StandardDataOffset);
        BinaryPrimitives.WriteUInt32BigEndian(destination[4..], (uint)(ResourceFork.StandardDataOffset + layout.DataLength));
        BinaryPrimitives.WriteUInt32BigEndian(destination[8..], (uint)layout.DataLength);
        BinaryPrimitives.WriteUInt32BigEndian(destination[12..], (uint)layout.MapLength);
    }

    private void WriteMap(Layout layout, Span<byte> map)
    {
        // The copy of the header, the handle to the next map and the file reference number, which the Resource
        // Manager fills in, the attributes and the offsets of the type list and the name list.
        WriteHeader(layout, map);
        map[ResourceForkHeader.Size..(ResourceForkHeader.Size + 6)].Clear();
        BinaryPrimitives.WriteUInt16BigEndian(map[22..], MapAttributes);
        BinaryPrimitives.WriteUInt16BigEndian(map[24..], TypeListOffset);
        int nameList = layout.MapLength - layout.NameListLength;
        BinaryPrimitives.WriteUInt16BigEndian(map[26..], (ushort)nameList);

        var typeList = map[TypeListOffset..];
        BinaryPrimitives.WriteUInt16BigEndian(typeList, layout.TypeCount == 0 ? ResourceForkMap.NoTypes : (ushort)(layout.TypeCount - 1));
        int item = TypeListHeaderSize;
        int reference = TypeListHeaderSize + layout.TypeCount * ResourceTypeListItem.Size;
        int name = 0;
        foreach (var (type, resources) in _types)
        {
            type.AsReadOnlySpan().CopyTo(typeList[item..]);
            BinaryPrimitives.WriteUInt16BigEndian(typeList[(item + 4)..], (ushort)(resources.Count - 1));
            BinaryPrimitives.WriteUInt16BigEndian(typeList[(item + 6)..], (ushort)reference);
            item += ResourceTypeListItem.Size;

            foreach (var resource in resources)
            {
                var entry = typeList.Slice(reference, ResourceListEntry.Size);
                BinaryPrimitives.WriteInt16BigEndian(entry, resource.ID);
                if (resource.HasName)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(entry[2..], (ushort)name);
                    var nameBytes = resource.NameBytes;
                    map[nameList + name] = (byte)nameBytes.Length;
                    nameBytes.CopyTo(map[(nameList + name + 1)..]);
                    name += 1 + nameBytes.Length;
                }
                else
                {
                    BinaryPrimitives.WriteUInt16BigEndian(entry[2..], ResourceListEntry.NoName);
                }

                BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)resource.Attributes << 24 | (uint)resource.WriteOffset);
                BinaryPrimitives.WriteUInt32BigEndian(entry[8..], 0);
                reference += ResourceListEntry.Size;
            }
        }
    }
}
