using System.Diagnostics;
using ResourceForkReader.Utilities;

namespace ResourceForkReader.Records;

/// <summary>
/// Represents a string word count record ('WSTR') in a resource fork.
/// </summary>
public readonly struct StringWordCountRecord
{
    /// <summary>
    /// The longest string a 'WSTR' resource holds, in characters.
    /// </summary>
    public const int MaxLength = ushort.MaxValue;

    /// <summary>
    /// The minimum size of a string word count record in bytes.
    /// </summary>
    public const int MinSize = 2;

    /// <summary>
    /// Gets the string value.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringWordCountRecord"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A span containing at least 2 byte for length plus the string data.</param>
    /// <exception cref="ArgumentException">Thrown when data is empty or too short for the specified string length.</exception>
    public StringWordCountRecord(ReadOnlySpan<byte> data)
    {
        int offset = 0;

        Value = SpanUtilities.ReadPascalStringWordCount(data, out var valueBytesRead);
        offset += valueBytesRead;

        Debug.Assert(offset == data.Length, "Did not consume all bytes for StringRecord.");
    }

    /// <summary>
    /// Gets the size of the 'WSTR' resource that holds a string: its 2-byte length and one byte for each character.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The size in bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the string is longer than <see cref="MaxLength"/> characters,
    /// or has a character that Mac OS Roman doesn't have.</exception>
    public static int GetByteCount(ReadOnlySpan<char> value) =>
        SpanUtilities.GetPascalStringByteCount(value, lengthSize: 2, nameof(value));

    /// <summary>
    /// Writes the data of a 'WSTR' resource that holds a string: its big-endian 2-byte length, then its characters
    /// in Mac OS Roman.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <param name="destination">The destination; at least <see cref="GetByteCount"/> bytes long.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException">Thrown when the string is longer than <see cref="MaxLength"/> characters,
    /// has a character that Mac OS Roman doesn't have, or doesn't fit in the destination.</exception>
    public static int Write(ReadOnlySpan<char> value, Span<byte> destination) =>
        SpanUtilities.WritePascalString(value, destination, lengthSize: 2, nameof(value));

    /// <summary>
    /// Gets the data of a 'WSTR' resource that holds a string, ready for <see cref="ResourceForkBuilder.Add"/>.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The resource's data.</returns>
    /// <exception cref="ArgumentException">Thrown when the string is longer than <see cref="MaxLength"/> characters,
    /// or has a character that Mac OS Roman doesn't have.</exception>
    public static byte[] GetBytes(ReadOnlySpan<char> value)
    {
        byte[] result = new byte[GetByteCount(value)];
        Write(value, result);
        return result;
    }
}
