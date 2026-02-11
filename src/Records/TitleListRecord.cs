using System.Diagnostics;
using ResourceForkReader.Utilities;

namespace ResourceForkReader.Records;

/// <summary>
/// Represents a Title List Record ('Tlst') in a resource fork.
/// </summary>
public readonly struct TitleListRecord
{
    /// <summary>
    /// Gets the list of title types.
    /// </summary>
    public List<String4> Types { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="TitleListRecord"/> struct.
    /// </summary>
    /// <param name="data">The data for the Title List Record.</param>
    /// <exception cref="ArgumentException">>Thrown if the data length is not a multiple of 4 bytes.</exception>
    public TitleListRecord(ReadOnlySpan<byte> data)
    {
        if (data.Length % 4 != 0)
        {
            throw new ArgumentException("Data length must be a multiple of 4 bytes.", nameof(data));
        }

        // Structure not documented but can be reverse engineered from existing resource forks.
        int offset = 0;

        var count = data.Length / 4;
        var types = new List<String4>(count);
        for (int i = 0; i < count; i++)
        {
            types.Add(new String4(data.Slice(offset, String4.Size)));
            offset += String4.Size;
        }

        Types = types;

        Debug.Assert(offset == data.Length, "Did not consume all bytes for TitleListRecord.");
    }
}
