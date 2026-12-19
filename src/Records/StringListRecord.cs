using System.Buffers.Binary;
using System.Runtime.InteropServices;
using MacOSRoman;
using MacTypes;

namespace ResourceForkReader.Records;

/// <summary>
/// Represents a string list resource ('STR#') containing multiple Pascal-style strings.
/// </summary>
public readonly struct StringListRecord
{
    /// <summary>
    /// The most strings a 'STR#' resource holds.
    /// </summary>
    public const int MaxCount = ushort.MaxValue;

    /// <summary>
    /// The longest string a 'STR#' resource holds, in characters.
    /// </summary>
    public const int MaxLength = PascalString.MaxLength;

    /// <summary>
    /// Gets the list of strings.
    /// </summary>
    public List<string> Values { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringListRecord"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A span containing at least 2 bytes for the string count, followed by length-prefixed strings.</param>
    /// <exception cref="ArgumentException">Thrown when data is too short.</exception>
    public StringListRecord(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            throw new ArgumentException("Data must be at least 2 bytes long.", nameof(data));
        }

        int offset = 0;
        var stringCount = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
        offset += 2;

        var strings = new List<string>(stringCount);
        for (int i = 0; i < stringCount; i++)
        {
            strings.Add(PascalString.Read(data[offset..], out int bytesRead));
            offset += bytesRead;
        }

        Values = strings;
    }

    /// <summary>
    /// Gets the size of the 'STR#' resource that holds a list of strings: a 2-byte count, then each string's length
    /// byte and one byte for each of its characters.
    /// </summary>
    /// <param name="values">The strings.</param>
    /// <returns>The size in bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when there are more than <see cref="MaxCount"/> strings, or a string
    /// is longer than <see cref="MaxLength"/> characters or has a character that Mac OS Roman doesn't have.</exception>
    public static int GetByteCount(params ReadOnlySpan<string> values)
    {
        if (values.Length > MaxCount)
        {
            throw new ArgumentException($"A string list can hold at most {MaxCount} strings.", nameof(values));
        }

        int byteCount = 2;
        for (int i = 0; i < values.Length; i++)
        {
            string value = values[i];
            ArgumentNullException.ThrowIfNull(value, nameof(values));
            if (value.Length > MaxLength)
            {
                throw new ArgumentException($"String {i} has {value.Length} characters; a string can have at most {MaxLength}.", nameof(values));
            }

            int unencodable = MacRoman.IndexOfUnencodable(value);
            if (unencodable >= 0)
            {
                throw new ArgumentException($"Mac OS Roman has no character U+{(int)value[unencodable]:X4} ('{value[unencodable]}'), at index {unencodable} of string {i}.", nameof(values));
            }

            byteCount += 1 + value.Length;
        }

        return byteCount;
    }

    /// <summary>
    /// Writes the data of a 'STR#' resource that holds a list of strings: their big-endian 2-byte count, then each
    /// string's length byte and its characters in Mac OS Roman.
    /// </summary>
    /// <param name="values">The strings.</param>
    /// <param name="destination">The destination; at least <see cref="GetByteCount"/> bytes long.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException">Thrown when there are more than <see cref="MaxCount"/> strings, a string is
    /// longer than <see cref="MaxLength"/> characters or has a character that Mac OS Roman doesn't have, or the
    /// strings don't fit in the destination.</exception>
    public static int Write(ReadOnlySpan<string> values, Span<byte> destination)
    {
        int byteCount = GetByteCount(values);
        if (destination.Length < byteCount)
        {
            throw new ArgumentException($"The destination is too short: the strings need {byteCount} bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16BigEndian(destination, (ushort)values.Length);
        int offset = 2;
        foreach (string value in values)
        {
            offset += PascalString.Write(value, destination[offset..]);
        }

        return offset;
    }

    /// <summary>
    /// Gets the data of a 'STR#' resource that holds a list of strings, ready for
    /// <see cref="ResourceForkBuilder.Add"/>.
    /// </summary>
    /// <param name="values">The strings.</param>
    /// <returns>The resource's data.</returns>
    /// <exception cref="ArgumentException">Thrown when there are more than <see cref="MaxCount"/> strings, or a string
    /// is longer than <see cref="MaxLength"/> characters or has a character that Mac OS Roman doesn't have.</exception>
    public static byte[] GetBytes(params ReadOnlySpan<string> values)
    {
        byte[] result = new byte[GetByteCount(values)];
        Write(values, result);
        return result;
    }

    /// <summary>
    /// Gets the data of a 'STR#' resource that holds a list of strings, such as the <see cref="Values"/> of one
    /// read from a fork.
    /// </summary>
    /// <param name="values">The strings.</param>
    /// <returns>The resource's data.</returns>
    /// <exception cref="ArgumentException">Thrown when there are more than <see cref="MaxCount"/> strings, or a string
    /// is longer than <see cref="MaxLength"/> characters or has a character that Mac OS Roman doesn't have.</exception>
    public static byte[] GetBytes(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return values switch
        {
            List<string> list => GetBytes(CollectionsMarshal.AsSpan(list)),
            string[] array => GetBytes(array.AsSpan()),
            _ => GetBytes([.. values]),
        };
    }
}
