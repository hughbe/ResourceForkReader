using System.Buffers.Binary;
using System.Diagnostics;
using MacTypes;

namespace ResourceForkReader.Records;

/// <summary>
/// Represents a file reference ('FREF') in a resource fork.
/// </summary>
public readonly struct FileReferenceRecord
{
    /// <summary>
    /// The minimum size of a File Reference Record in bytes.
    /// </summary>
    public const int MinSize = 7;

    /// <summary>
    /// Gets the file reference type.
    /// </summary>
    public FourCharCode Type { get; }

    /// <summary>
    /// Gets the local icon ID.
    /// </summary>
    public ushort LocalIconID { get; }

    /// <summary>
    /// Gets the name of the file reference.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileReferenceRecord"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A span containing the file reference data.</param>
    public FileReferenceRecord(ReadOnlySpan<byte> data)
    {
        if (data.Length < MinSize)
        {
            throw new ArgumentException("Data is too short to be a valid FileReferenceRecord.", nameof(data));
        }

        int offset = 0;

        Type = new FourCharCode(data.Slice(offset, FourCharCode.Size));
        offset += FourCharCode.Size;

        LocalIconID = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;

        // Seen not enough data for name.
        var nameLength = data[offset];
        if (offset + 1 + nameLength > data.Length)
        {
            Name = string.Empty;
        }
        else
        {
            Name = PascalString.Read(data[offset..], out var nameBytesRead);
            offset += nameBytesRead;
        }

        Debug.Assert(offset <= data.Length, "Did not consume all data for FileReferenceRecord.");
    }
}
