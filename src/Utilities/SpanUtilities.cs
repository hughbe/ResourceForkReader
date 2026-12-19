using System.Buffers.Binary;
using System.Diagnostics;
using MacOSRoman;

namespace ResourceForkReader.Utilities;

internal static class SpanUtilities
{
    /// <summary>
    /// Reads a fixed number of Mac OS Roman characters that are padded with NULs, such as the 4-character strings in
    /// an 'itl0' or 'itl1' resource.
    /// </summary>
    /// <param name="data">The characters and their padding.</param>
    /// <returns>The characters before the first NUL, or all of them when there is none.</returns>
    public static string ReadNulPaddedString(ReadOnlySpan<byte> data)
    {
        int length = data.IndexOf((byte)0);
        return MacRoman.GetString(length < 0 ? data : data[..length]);
    }

    /// <summary>
    /// Reads an HFS timestamp from the specified span and converts it to a <see cref="DateTime"/>.
    /// </summary>
    /// <param name="data">The span containing the data.</param>
    /// <returns>The corresponding <see cref="DateTime"/> value.</returns>
    public static DateTime ReadMacOSTimestampLong(ReadOnlySpan<byte> data)
    {
        Debug.Assert(data.Length >= 8, "Data span must contain at least 8 bytes for the timestamp.");

        // 8 bytes MacOS timestamp
        var timestamp = BinaryPrimitives.ReadUInt64BigEndian(data);

        // MacOS timestamps are seconds since 00:00:00 on January 1, 1904
        var epoch = new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return epoch.AddSeconds(timestamp);
    }

    /// <summary>
    /// Reads a list of monochrome images from the given span.
    /// </summary>
    /// <param name="data">The span containing the image data.</param>
    /// <param name="width">The width of each image in pixels.</param>
    /// <param name="height">The height of each image in pixels.</param>
    /// <param name="bytesRead">Outputs the total number of bytes read from the span.</param>
    /// <returns>>A list of byte arrays, each representing a monochrome image.</returns>
    /// <exception cref="ArgumentException">Thrown when the width is not a multiple of 8.</exception>
    public static List<byte[]> ReadMonochromeImageList(ReadOnlySpan<byte> data, int width, int height, out int bytesRead)
    {
        if (width % 8 != 0)
        {
            throw new ArgumentException("Width must be a multiple of 8 for monochrome images.", nameof(width));
        }

        int imageSize = (width + 7) / 8 * height;
        var numberOfImages = data.Length / imageSize;

        var images = new List<byte[]>(numberOfImages);
        int offset = 0;

        for (int i = 0; i < numberOfImages; i++)
        {
            var imageData = data.Slice(offset, imageSize).ToArray();
            images.Add(imageData);
            offset += imageSize;
        }

        bytesRead = offset;
        return images;
    }
}
