
# ResourceForkReader

ResourceForkReader is a .NET library for reading and writing classic Mac resource fork files. It reads headers, maps, names and resource data, and builds forks: copy an existing fork, add, change and remove resources, and write the result.

---

## Features

- Read and parse resource fork files (e.g., from classic Mac applications)
- Access resource types, IDs, names, and data
- Write resource forks laid out as the Resource Manager writes them
- Support for common resource record types
- Utility methods for working with resource data
- Low-level access to resource fork structure (headers, maps, attributes)

---

## Installation

Install via NuGet:

```sh
dotnet add package ResourceForkReader
```

Or via the NuGet Package Manager:

```sh
Install-Package ResourceForkReader
```

---

## Quick Start Example

```csharp
using ResourceForkReader;
using System.IO;

// Open a resource fork file
using var stream = File.OpenRead("MyResourceFile.res");

// Parse the resource fork
var resourceFork = new ResourceFork(stream);

// List all resource types and entries
foreach (var (type, entries) in resourceFork.Map.Types)
{
    Console.WriteLine($"Type: {type}");
    foreach (var entry in entries)
    {
        Console.WriteLine($"  ID: {entry.ID}, Attributes: {entry.Attributes}");
        // Read resource data
        byte[] data = resourceFork.GetResourceData(entry);
        // ... process data ...
    }
}
```

---

## API Overview

### ResourceFork

- `ResourceFork(Stream stream)`: Parses a resource fork from a seekable, readable stream, starting at its current position. The map is read into memory, so names are read without going back to the stream.
- `Header`: Gets the `ResourceForkHeader` (offsets and lengths for data/map sections).
- `Map`: Gets the `ResourceForkMap` (resource types, entries, and structure).
- `TryGetResource(FourCharCode type, short id, out ResourceListEntry entry)`: Finds the first resource with a type and ID, as the Resource Manager does.
- `GetResourceData(ResourceListEntry entry)`: Returns the resource data as a byte array.
- `GetResourceData(ResourceListEntry entry, Stream output)`: Writes resource data to a stream.
- `GetResourceDataLength(ResourceListEntry entry)`: Returns the length of the resource data.
- `TryGetNameBytes(ResourceListEntry entry, out ReadOnlySpan<byte> name)`: Gets the bytes of a resource's name, in Mac OS Roman.
- `GetSystemData()`, `GetApplicationData()`: Read the 112 bytes reserved for the system and the 128 bytes available to the application, which come between the header and the resource data.

Reading a resource's data or name checks that it lies inside the fork's data or map, and throws `ArgumentException` if it doesn't.

### ResourceForkHeader

- `DataOffset`, `MapOffset`, `DataLength`, `MapLength`: Offsets and lengths for resource data and map sections.

### ResourceForkMap

- `Types`: `OrderedDictionary<FourCharCode, List<ResourceListEntry>>` mapping 4-char type codes (e.g., "CODE", "STR#") to resource entries, in the order the map lists them. A type the map lists twice has the entries of both. `FourCharCode` implicitly converts to and from a `string` of four characters.
- `ResourceTypeCount`: The number of resource types minus 1, as the map stores it; `ResourceForkMap.NoTypes` (0xFFFF) when there are none.

### ResourceTypeListItem

- `Type`: 4-character resource type code (`FourCharCode`).
- `ResourceCount`: Number of resources of this type minus 1.
- `ResourceListOffset`: Offset to the list of resources of this type.

### ResourceListEntry

- `ID`: Resource ID (short).
- `NameOffset`: Offset to the resource name, or `ResourceListEntry.NoName` (0xFFFF) for a resource with no name.
- `Attributes`: Resource attributes (see below).
- `DataOffset`: Offset to the resource data.
- `ReservedHandle`: Reserved for handle to resource.
- `GetName(ResourceFork fork)`: The resource name, or an empty string if it has none.

### ResourceForkBuilder

- `ResourceForkBuilder()`: An empty fork.
- `ResourceForkBuilder(ResourceFork fork)`: A copy of a fork's resources, system data, application data and map attributes.
- `Add(FourCharCode type, short id, ReadOnlyMemory<byte> data, string? name, ResourceAttributes attributes)`: Adds a resource, after the others of its type. Throws if there is already a resource with that type and ID.
- `TryGetResource(FourCharCode type, short id, out ResourceForkBuilderEntry? resource)`, `GetResources(FourCharCode type)`, `Resources`, `Types`, `Count`: Find resources.
- `Remove(FourCharCode type, short id)`: Removes a resource, and its type when it was the last of that type.
- `SystemData`, `ApplicationData`, `MapAttributes`: The bytes between the header and the data, and the map's attributes.
- `ToArray()`, `WriteTo(Stream stream)`, `WriteTo(Span<byte> destination)`, `GetLength()`: Write the fork.

A `ResourceForkBuilderEntry` has the resource's `Type` and `ID`, and `Name`, `Attributes` and `Data`, which can be changed. A name is at most 255 bytes of Mac OS Roman; `null` means no name, which is not the same as an empty name.

### Types from MacTypes

Resource types, file types and creators are `FourCharCode` values, and records give 4-byte dates as `MacTimestamp`
values, whose `ToDateTime()` is the local time the Mac stored, of `DateTimeKind.Unspecified`. Both types come from the
[MacTypes](https://github.com/hughbe/MacTypes) package, which the library depends on. A `FourCharCode` always has four
characters, so `"STR "` needs its trailing space, and a code with NUL bytes keeps them in its string.

### ResourceAttributes (enum)

- `None`, `Changed`, `Preload`, `Protected`, `Locked`, `Purgeable`, `SystemHeap`, etc.

---

## Advanced Usage

### Reading Resource Data to a Stream

```csharp
using var output = File.Create("resource.bin");
int length = resourceFork.GetResourceData(entry, output);
Console.WriteLine($"Wrote {length} bytes");
```

### Inspecting Resource Fork Structure

```csharp
Console.WriteLine($"DataOffset: {header.DataOffset}, MapOffset: {header.MapOffset}");
Console.WriteLine($"Resource Types: {map.ResourceTypeCount}");
```

### Writing a Resource Fork

```csharp
using ResourceForkReader.Records;

using var input = File.OpenRead("System.res");
var builder = new ResourceForkBuilder(new ResourceFork(input));

// Change a resource's data, add a resource and remove one.
if (builder.TryGetResource("STR ", -8192, out var printer))
{
    printer.Data = StringRecord.GetBytes("LaserWriter");
}

builder.Add("STR ", 128, StringRecord.GetBytes("Hello"), name: "Greeting");
builder.Remove("ICON", 1);

File.WriteAllBytes("System copy.res", builder.ToArray());
```

The builder writes the fork as the Resource Manager lays it out: the header, the system and application data, the resource data from offset 256, then the map, with its copy of the header, the type list, the reference lists and the names in the order of the types and their resources. Resources read from a fork keep the order of their data, a changed resource keeps its place, and a new resource's data goes after the rest. Resources that shared their data still share it. The map's handles and file reference number, which the Resource Manager fills in when it opens a fork, are written as zero. The builder keeps the memory it is given for each resource's data rather than a copy.

A fork read and written again with nothing changed has the same resources, names, attributes and data. Of the 496 sample forks, 369 are already laid out this way and come out byte for byte the same, apart from the handles and file reference number.

### Working with String Resources

Resource type keys are `FourCharCode` values, which implicitly convert to and from `string`:

```csharp
using ResourceForkReader.Records;

// A string literal of four characters converts to a FourCharCode
var strEntries = resourceFork.Map.Types["STR "];
foreach (var entry in strEntries)
{
    var stringRecord = new StringRecord(resourceFork.GetResourceData(entry));
    Console.WriteLine($"String: {stringRecord.Value}");
}

// Read a 'STR#' (string list) resource
var strListEntries = resourceFork.Map.Types["STR#"];
foreach (var entry in strListEntries)
{
    var stringList = new StringListRecord(resourceFork.GetResourceData(entry));
    foreach (var str in stringList.Values)
    {
        Console.WriteLine($"  - {str}");
    }
}
```

To write string resources, `StringRecord.GetBytes`, `StringListRecord.GetBytes` and `StringWordCountRecord.GetBytes`
give the data of a `STR `, `STR#` or `WSTR` resource: each string's length (one byte, or two for `WSTR`) and then its
characters in Mac OS Roman. `GetByteCount` and `Write` do the same into a span without allocating. They throw
`ArgumentException` for a string longer than the length can hold (255 characters, or 65,535 for `WSTR`), for a list of
more than 65,535 strings, and for a character Mac OS Roman doesn't have.

```csharp
builder.Add("STR ", 128, StringRecord.GetBytes("Hello"));
builder.Add("STR#", 129, StringListRecord.GetBytes("Yes", "No", "Cancel"));
```

---

## Dumper CLI

A command-line tool for inspecting and extracting resources from resource fork files.

### Usage

```sh
dotnet run --project dumper -- <command> [options]
```

### Commands

| Command | Description |
|---------|-------------|
| `header <input>` | Dump the resource fork header information |
| `list <input>` | List all resource types and entries |
| `hexdump <input> <type> <id>` | Hex dump a resource's data |
| `extract <input>` | Extract resources from the resource fork |

### Examples

```sh
# Show header information
dotnet run --project dumper -- header MyResourceFile.res

# List all resources
dotnet run --project dumper -- list MyResourceFile.res

# List only 'STR#' resources in brief mode
dotnet run --project dumper -- list MyResourceFile.res -t "STR#" -b

# Hex dump a specific resource (type 'ICON', ID 128)
dotnet run --project dumper -- hexdump MyResourceFile.res ICON 128

# Hex dump with offset and byte limit
dotnet run --project dumper -- hexdump MyResourceFile.res CODE 0 --offset 16 -n 512

# Extract all resources to a directory
dotnet run --project dumper -- extract MyResourceFile.res -o output

# Extract only 'snd ' resources (dry run)
dotnet run --project dumper -- extract MyResourceFile.res -t "snd " --dry-run
```

The dumper shows a control character in a resource type, such as a NUL, as an escape such as `\x00`, and `-t` takes a
type in that form too.

---

## Benchmarks

Run the benchmarks with:

```sh
dotnet run --project benchmarks -c Release
```

| Benchmark | Time | Allocated |
|---|---|---|
| ReadSmallFork (~1.8 KB file) | 316 ns | 1.3 KB |
| ReadMediumFork (~384 KB file) | 2.9 µs | 12.1 KB |
| ReadLargeFork (~655 KB file) | 5.1 µs | 36.7 KB |
| GetAllResourceData_Medium (every resource of the 384 KB file) | 218 µs | 400 KB |
| GetAllNames_Large (every name in the 655 KB file) | 18.6 µs | 67.2 KB |
| RewriteFork_Large (read the 655 KB fork into a builder and write it) | 481 µs | 1,461 KB |
| ReplaceResource_Large (the same, changing one resource) | 608 µs | 1,461 KB |

These were measured with BenchmarkDotNet's short job on a machine under heavy load, so the times are approximate.

---

## Resource Fork Structure

- **Header**: Contains offsets and lengths for the data and map sections.
- **Map**: Contains a copy of the header, resource type list, and resource name list.
- **Types**: Each type (e.g., "CODE", "STR#") has a list of entries.
- **Entries**: Each entry has an ID, attributes, data offset, and optional name.

---

## Releasing

Pushing a version tag such as `v1.0.1` runs `.github/workflows/release.yml`. It builds and tests the library, packs
it with the tag's version, and publishes the package and its symbols to NuGet with Trusted Publishing, so no API key
is stored. It needs a Trusted Publishing policy on nuget.org for this repository and `release.yml`, and the
repository secret `NUGET_USER` set to the nuget.org account name.

```bash
git tag v1.0.1
git push origin v1.0.1
```

## License

MIT License.
