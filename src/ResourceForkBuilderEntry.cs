using MacOSRoman;
using ResourceForkReader.Utilities;

namespace ResourceForkReader;

/// <summary>
/// A resource in a <see cref="ResourceForkBuilder"/>: its type, ID, name, attributes and data.
/// </summary>
public sealed class ResourceForkBuilderEntry
{
    /// <summary>
    /// The longest name a resource can have, in bytes.
    /// </summary>
    public const int MaxNameLength = byte.MaxValue;

    private ReadOnlyMemory<byte> _data;
    private byte[]? _name;

    internal ResourceForkBuilderEntry(String4 type, short id, ReadOnlyMemory<byte> data, byte[]? name, ResourceAttributes attributes, long dataOrder, int sourceOffset)
    {
        Type = type;
        ID = id;
        _data = data;
        _name = name;
        Attributes = attributes;
        DataOrder = dataOrder;
        SourceOffset = sourceOffset;
    }

    /// <summary>
    /// Gets the resource's type.
    /// </summary>
    public String4 Type { get; }

    /// <summary>
    /// Gets the resource's ID.
    /// </summary>
    public short ID { get; }

    /// <summary>
    /// Gets or sets the resource's attributes.
    /// </summary>
    public ResourceAttributes Attributes { get; set; }

    /// <summary>
    /// Gets or sets the resource's name, or <see langword="null"/> for a resource with no name. The name is stored in
    /// Mac OS Roman, at most <see cref="MaxNameLength"/> bytes.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the name is too long, or has a character that Mac OS Roman
    /// doesn't have.</exception>
    public string? Name
    {
        get => _name is null ? null : MacRoman.GetString(_name);
        set => _name = EncodeName(value);
    }

    /// <summary>
    /// Gets the bytes of the resource's name in Mac OS Roman, without its length byte; empty for a resource with no
    /// name.
    /// </summary>
    public ReadOnlySpan<byte> NameBytes => _name;

    /// <summary>
    /// Gets whether the resource has a name. A resource can have an empty name, which is not the same as no name.
    /// </summary>
    public bool HasName => _name is not null;

    /// <summary>
    /// Gets or sets the resource's data. The builder keeps the memory it is given rather than a copy, so the bytes
    /// must not change until the fork is written.
    /// </summary>
    public ReadOnlyMemory<byte> Data
    {
        get => _data;
        set
        {
            _data = value;
            SourceOffset = -1;
        }
    }

    // Where the data goes among the fork's data: the offset it had in the fork it was read from, or a number after
    // all of those for a resource added later. Changing the data keeps its place.
    internal long DataOrder { get; }

    // The data's offset in the fork it was read from, while the data is unchanged; otherwise -1. Resources that shared
    // their data there share it when written.
    internal int SourceOffset { get; private set; }

    // The data's offset in the fork being written.
    internal int WriteOffset { get; set; }

    internal static byte[]? EncodeName(string? name)
    {
        if (name is null)
        {
            return null;
        }

        if (name.Length > MaxNameLength)
        {
            throw new ArgumentException($"A resource name can be at most {MaxNameLength} characters.", nameof(name));
        }

        int unencodable = MacRoman.IndexOfUnencodable(name);
        if (unencodable >= 0)
        {
            throw new ArgumentException($"Mac OS Roman has no character '{name[unencodable]}'.", nameof(name));
        }

        return MacRoman.GetBytes(name);
    }
}
