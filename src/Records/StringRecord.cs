using System.Diagnostics;
using ResourceForkReader.Utilities;

namespace ResourceForkReader.Records;

/// <summary>
/// Represents a string record ('STR ') in a resource fork.
/// </summary>
public readonly struct StringRecord
{
    /// <summary>
    /// The longest string a 'STR ' resource holds, in characters.
    /// </summary>
    public const int MaxLength = byte.MaxValue;

    /// <summary>
    /// Gets the string value.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Gets the remaining data after the string.
    /// </summary>
    public byte[] RemainingData { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="StringRecord"/> struct by parsing binary data.
    /// </summary>
    /// <param name="data">A span containing at least 1 byte for length plus the string data.</param>
    /// <exception cref="ArgumentException">Thrown when data is empty or too short for the specified string length.</exception>
    public StringRecord(ReadOnlySpan<byte> data)
    {
        int offset = 0;

        Value = SpanUtilities.ReadPascalString(data, out var valueBytesRead);
        offset += valueBytesRead;

        // Seen cases where string length is odd, followed by a padding byte.
        // Or there are additional zero bytes after the string.
        RemainingData = data[offset..].ToArray();
        offset += RemainingData.Length;

        Debug.Assert(offset == data.Length, "Did not consume all bytes for StringRecord.");
    }

    /// <summary>
    /// Gets the size of the 'STR ' resource that holds a string: its length byte and one byte for each character.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The size in bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when the string is longer than <see cref="MaxLength"/> characters,
    /// or has a character that Mac OS Roman doesn't have.</exception>
    public static int GetByteCount(ReadOnlySpan<char> value) =>
        SpanUtilities.GetPascalStringByteCount(value, lengthSize: 1, nameof(value));

    /// <summary>
    /// Writes the data of a 'STR ' resource that holds a string: its length byte, then its characters in Mac OS Roman.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <param name="destination">The destination; at least <see cref="GetByteCount"/> bytes long.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException">Thrown when the string is longer than <see cref="MaxLength"/> characters,
    /// has a character that Mac OS Roman doesn't have, or doesn't fit in the destination.</exception>
    public static int Write(ReadOnlySpan<char> value, Span<byte> destination) =>
        SpanUtilities.WritePascalString(value, destination, lengthSize: 1, nameof(value));

    /// <summary>
    /// Gets the data of a 'STR ' resource that holds a string, ready for <see cref="ResourceForkBuilder.Add"/>.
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
