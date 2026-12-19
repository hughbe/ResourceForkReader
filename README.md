
# ResourceForkReader

ResourceForkReader is a .NET library for reading and parsing classic Mac resource fork files. It provides a simple API to extract resources, inspect headers, and work with resource data in modern .NET applications.

---

## Features

- Read and parse resource fork files (e.g., from classic Mac applications)
- Access resource types, IDs, names, and data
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

- `ResourceFork(Stream stream)`: Parses a resource fork from a seekable, readable stream.
- `Header`: Gets the `ResourceForkHeader` (offsets and lengths for data/map sections).
- `Map`: Gets the `ResourceForkMap` (resource types, entries, and structure).
- `GetResourceData(ResourceListEntry entry)`: Returns the resource data as a byte array.
- `GetResourceData(ResourceListEntry entry, Stream output)`: Writes resource data to a stream.

### ResourceForkHeader

- `DataOffset`, `MapOffset`, `DataLength`, `MapLength`: Offsets and lengths for resource data and map sections.

### ResourceForkMap

- `Types`: `Dictionary<String4, List<ResourceListEntry>>` mapping 4-char type codes (e.g., "CODE", "STR#") to resource entries. `String4` implicitly converts to/from `string`.
- `ResourceTypeCount`: Number of resource types in the map.

### ResourceTypeListItem

- `Type`: 4-character resource type code (`String4`).
- `ResourceCount`: Number of resources of this type.
- `ResourceListOffset`: Offset to the list of resources of this type.

### ResourceListEntry

- `ID`: Resource ID (short).
- `NameOffset`: Offset to the resource name (if present).
- `Attributes`: Resource attributes (see below).
- `DataOffset`: Offset to the resource data.
- `ReservedHandle`: Reserved for handle to resource.

### String4

A zero-allocation inline array struct for 4-byte resource type codes (e.g., `CODE`, `STR#`).

- Implicit conversion to and from `string` for convenient dictionary lookups and switch statements.
- Efficient equality and hashing via raw integer comparison.
- Used throughout the library for resource type codes, creator codes, and other 4-byte identifiers.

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

### Working with String Resources

Resource type keys use the `String4` struct, which implicitly converts to and from `string`:

```csharp
using ResourceForkReader.Records;

// String4 supports implicit conversion from string literals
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

---

## Benchmarks

Run the benchmarks with:

```sh
dotnet run --project benchmarks -c Release
```

| Benchmark | Time | Allocated |
|---|---|---|
| ReadSmallFork (~1.8 KB file) | 151.5 ns | 1.01 KB |
| ReadMediumFork (~384 KB file) | 1,302 ns | 7.66 KB |
| ReadLargeFork (~655 KB file) | 3,262 ns | 18.77 KB |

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
