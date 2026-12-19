using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using MacTypes;
using ResourceForkReader;

public sealed class Program
{
    public static int Main(string[] args)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.SetApplicationName("resource-fork-dumper");
            config.ValidateExamples();

            config.AddCommand<HeaderCommand>("header")
                .WithDescription("Dump the resource fork header information.");

            config.AddCommand<ListCommand>("list")
                .WithDescription("List all resource types and entries in the resource fork.");

            config.AddCommand<HexDumpCommand>("hexdump")
                .WithDescription("Hex dump a resource's data.");

            config.AddCommand<ExtractCommand>("extract")
                .WithDescription("Extract resources from the resource fork.");
        });

        return app.Run(args);
    }
}

class InputSettings : CommandSettings
{
    [CommandArgument(0, "<input>")]
    [Description("Path to the resource fork file.")]
    public required string Input { get; init; }
}

sealed class HeaderCommand : AsyncCommand<InputSettings>
{
    public override Task<int> ExecuteAsync(CommandContext context, InputSettings settings, CancellationToken cancellationToken)
    {
        var input = new FileInfo(settings.Input);
        if (!input.Exists)
        {
            AnsiConsole.MarkupLine($"[red]Input file not found[/]: {input.FullName}");
            return Task.FromResult(-1);
        }

        using var stream = input.OpenRead();
        ResourceFork fork;
        try
        {
            fork = new ResourceFork(stream);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to read resource fork[/]: {ex.Message}");
            return Task.FromResult(-1);
        }

        var header = fork.Header;
        var mapHeader = fork.Map.Header;

        AnsiConsole.MarkupLine("[bold underline]Resource Fork Header[/]");
        AnsiConsole.WriteLine();

        var table = new Table();
        table.AddColumn("Field");
        table.AddColumn("Value");
        table.Border = TableBorder.Rounded;

        table.AddRow("Data Offset", $"0x{header.DataOffset:X8} ({header.DataOffset})");
        table.AddRow("Map Offset", $"0x{header.MapOffset:X8} ({header.MapOffset})");
        table.AddRow("Data Length", $"{header.DataLength:N0} bytes");
        table.AddRow("Map Length", $"{header.MapLength:N0} bytes");

        table.AddRow("[dim]──────────────────[/]", "[dim]──────────────────[/]");
        table.AddRow("[bold]Map Header[/]", "");
        table.AddRow("Map Attributes", $"0x{mapHeader.Attributes:X4}");
        table.AddRow("Type List Offset", $"0x{mapHeader.ResourceTypeListOffset:X4} ({mapHeader.ResourceTypeListOffset})");
        table.AddRow("Name List Offset", $"0x{mapHeader.ResourceNameListOffset:X4} ({mapHeader.ResourceNameListOffset})");

        table.AddRow("[dim]──────────────────[/]", "[dim]──────────────────[/]");
        var typeCount = fork.Map.Types.Count;
        var resourceCount = fork.Map.Types.Values.Sum(e => e.Count);
        table.AddRow("Resource Types", typeCount.ToString());
        table.AddRow("Total Resources", resourceCount.ToString());

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        return Task.FromResult(0);
    }
}

sealed class ListSettings : InputSettings
{
    [CommandOption("-b|--brief")]
    [Description("Show only the summary table without detailed entry information.")]
    public bool Brief { get; init; }

    [CommandOption("-t|--type")]
    [Description("Filter by resource type (e.g. 'ICON', 'snd ').")]
    public string? Type { get; init; }

    [CommandOption("-f|--filter")]
    [Description("Filter resources by name pattern (supports * and ? wildcards).")]
    public string? Filter { get; init; }
}

sealed class ListCommand : AsyncCommand<ListSettings>
{
    public override Task<int> ExecuteAsync(CommandContext context, ListSettings settings, CancellationToken cancellationToken)
    {
        var input = new FileInfo(settings.Input);
        if (!input.Exists)
        {
            AnsiConsole.MarkupLine($"[red]Input file not found[/]: {input.FullName}");
            return Task.FromResult(-1);
        }

        using var stream = input.OpenRead();
        ResourceFork fork;
        try
        {
            fork = new ResourceFork(stream);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to read resource fork[/]: {ex.Message}");
            return Task.FromResult(-1);
        }

        Regex? filterRegex = null;
        if (!string.IsNullOrEmpty(settings.Filter))
        {
            var pattern = "^" + Regex.Escape(settings.Filter).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            filterRegex = new Regex(pattern, RegexOptions.IgnoreCase);
        }

        IEnumerable<KeyValuePair<FourCharCode, List<ResourceListEntry>>> types = fork.Map.Types;
        if (!string.IsNullOrEmpty(settings.Type))
        {
            types = types.Where(kvp => TypeCodes.Matches(kvp.Key, settings.Type)).ToList();
        }

        var totalTypes = fork.Map.Types.Count;
        var totalResources = fork.Map.Types.Values.Sum(e => e.Count);
        var filteredTypes = types.Count();
        var filteredResources = types.Sum(kvp => kvp.Value.Count);

        if (filteredTypes != totalTypes)
        {
            AnsiConsole.MarkupLine($"[green]Showing[/] {filteredTypes} of {totalTypes} type(s), {filteredResources} of {totalResources} resource(s).");
        }
        else
        {
            AnsiConsole.MarkupLine($"[green]Found[/] {totalTypes} type(s), {totalResources} resource(s).");
        }
        AnsiConsole.WriteLine();

        foreach (var (type, entries) in types.OrderBy(kvp => kvp.Key.ToString()))
        {
            var filteredEntries = filterRegex != null
                ? entries.Where(e => filterRegex.IsMatch(e.GetName(fork))).ToList()
                : entries;

            if (filterRegex != null && filteredEntries.Count == 0)
                continue;

            var countInfo = filterRegex != null
                ? $"{filteredEntries.Count} of {entries.Count}"
                : entries.Count.ToString();
            AnsiConsole.MarkupLine($"[bold underline]Type: '{Markup.Escape(TypeCodes.Format(type))}'[/] ({countInfo} resource(s))");
            AnsiConsole.WriteLine();

            var table = new Table();
            table.AddColumn("ID");
            table.AddColumn("Name");
            table.AddColumn("Attributes");
            table.AddColumn("Data Offset");
            table.AddColumn("Size");
            table.Border = TableBorder.Rounded;

            foreach (var entry in filteredEntries)
            {
                var name = entry.GetName(fork);
                var displayName = string.IsNullOrEmpty(name) ? "[dim]-[/]" : Markup.Escape(name);

                var attrs = entry.Attributes != ResourceAttributes.None
                    ? entry.Attributes.ToString()
                    : "[dim]-[/]";

                var data = fork.GetResourceData(entry);
                table.AddRow(
                    entry.ID.ToString(),
                    displayName,
                    attrs,
                    $"0x{entry.DataOffset:X6}",
                    $"{data.Length:N0} bytes"
                );
            }

            AnsiConsole.Write(table);
            AnsiConsole.WriteLine();

            if (!settings.Brief)
            {
                foreach (var entry in filteredEntries)
                {
                    var name = entry.GetName(fork);
                    var title = string.IsNullOrEmpty(name)
                        ? $"ID {entry.ID}"
                        : $"ID {entry.ID}: {name}";

                    var detailTable = new Table();
                    detailTable.AddColumn("Field");
                    detailTable.AddColumn("Value");
                    detailTable.Border = TableBorder.Simple;
                    detailTable.Title = new TableTitle($"[bold]{Markup.Escape(title)}[/]");

                    detailTable.AddRow("Resource ID", entry.ID.ToString());
                    detailTable.AddRow("Name", string.IsNullOrEmpty(name) ? "(none)" : Markup.Escape(name));
                    detailTable.AddRow("Attributes", entry.Attributes.ToString());
                    detailTable.AddRow("Data Offset", $"0x{entry.DataOffset:X6}");
                    detailTable.AddRow("Name Offset", entry.NameOffset == 0xFFFF ? "(none)" : $"0x{entry.NameOffset:X4}");

                    var data = fork.GetResourceData(entry);
                    detailTable.AddRow("Data Size", $"{data.Length:N0} bytes");

                    AnsiConsole.Write(detailTable);
                    AnsiConsole.WriteLine();
                }
            }
        }

        return Task.FromResult(0);
    }
}

sealed class HexDumpSettings : InputSettings
{
    [CommandArgument(1, "<type>")]
    [Description("Resource type to dump (e.g. 'ICON', 'snd ').")]
    public required string Type { get; init; }

    [CommandArgument(2, "<id>")]
    [Description("Resource ID to dump.")]
    public required short Id { get; init; }

    [CommandOption("-n|--bytes")]
    [Description("Maximum number of bytes to dump (default: 256).")]
    [DefaultValue(256)]
    public int MaxBytes { get; init; } = 256;

    [CommandOption("--offset")]
    [Description("Offset in bytes to start dumping from.")]
    [DefaultValue(0)]
    public int Offset { get; init; } = 0;
}

sealed class HexDumpCommand : AsyncCommand<HexDumpSettings>
{
    public override Task<int> ExecuteAsync(CommandContext context, HexDumpSettings settings, CancellationToken cancellationToken)
    {
        var input = new FileInfo(settings.Input);
        if (!input.Exists)
        {
            AnsiConsole.MarkupLine($"[red]Input file not found[/]: {input.FullName}");
            return Task.FromResult(-1);
        }

        using var stream = input.OpenRead();
        ResourceFork fork;
        try
        {
            fork = new ResourceFork(stream);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to read resource fork[/]: {ex.Message}");
            return Task.FromResult(-1);
        }

        var matchingType = fork.Map.Types
            .Where(kvp => TypeCodes.Matches(kvp.Key, settings.Type))
            .Select(kvp => (KeyValuePair<FourCharCode, List<ResourceListEntry>>?)kvp)
            .FirstOrDefault();

        if (matchingType == null)
        {
            AnsiConsole.MarkupLine($"[red]Resource type not found[/]: '{Markup.Escape(settings.Type)}'");
            AnsiConsole.MarkupLine($"Available types: {string.Join(", ", fork.Map.Types.Keys.Select(k => $"'{Markup.Escape(TypeCodes.Format(k))}'"))}");
            return Task.FromResult(-1);
        }

        var entry = matchingType.Value.Value.FirstOrDefault(e => e.ID == settings.Id);
        if (entry.ID != settings.Id && entry.DataOffset == 0 && entry.NameOffset == 0)
        {
            AnsiConsole.MarkupLine($"[red]Resource ID not found[/]: {settings.Id} in type '{Markup.Escape(settings.Type)}'");
            AnsiConsole.MarkupLine($"Available IDs: {string.Join(", ", matchingType.Value.Value.Select(e => e.ID))}");
            return Task.FromResult(-1);
        }

        var name = entry.GetName(fork);
        var data = fork.GetResourceData(entry);

        AnsiConsole.MarkupLine($"[bold]Type:[/] '{Markup.Escape(settings.Type)}'");
        AnsiConsole.MarkupLine($"[bold]ID:[/] {entry.ID}");
        if (!string.IsNullOrEmpty(name))
            AnsiConsole.MarkupLine($"[bold]Name:[/] {Markup.Escape(name)}");
        AnsiConsole.MarkupLine($"[bold]Size:[/] {data.Length:N0} bytes");
        AnsiConsole.WriteLine();

        DumpHex(data, settings.Offset, settings.MaxBytes);

        return Task.FromResult(0);
    }

    private static void DumpHex(byte[] data, int offset, int maxBytes)
    {
        if (offset >= data.Length)
        {
            AnsiConsole.MarkupLine("[yellow]Offset beyond end of data.[/]");
            return;
        }

        int endOffset = Math.Min(offset + maxBytes, data.Length);
        int bytesPerLine = 16;

        for (int i = offset; i < endOffset; i += bytesPerLine)
        {
            var hex = new System.Text.StringBuilder();
            var ascii = new System.Text.StringBuilder();

            hex.Append($"[dim]{i:X8}[/]  ");

            for (int j = 0; j < bytesPerLine; j++)
            {
                if (i + j < endOffset)
                {
                    byte b = data[i + j];
                    hex.Append($"{b:X2} ");
                    ascii.Append(b is >= 32 and < 127 ? (char)b : '.');
                }
                else
                {
                    hex.Append("   ");
                }

                if (j == 7) hex.Append(' ');
            }

            AnsiConsole.MarkupLine($"{hex} [dim]|[/]{Markup.Escape(ascii.ToString())}[dim]|[/]");
        }

        if (endOffset < data.Length)
        {
            AnsiConsole.MarkupLine($"[dim]... ({data.Length - endOffset:N0} more bytes)[/]");
        }
    }
}

sealed class ExtractSettings : InputSettings
{
    [CommandOption("-o|--output")]
    [Description("Output directory for extracted resources.")]
    public string? Output { get; init; }

    [CommandOption("-t|--type")]
    [Description("Filter by resource type (e.g. 'ICON', 'snd ').")]
    public string? Type { get; init; }

    [CommandOption("-f|--filter")]
    [Description("Filter resources by name pattern (supports * and ? wildcards).")]
    public string? Filter { get; init; }

    [CommandOption("--dry-run")]
    [Description("Show what would be extracted without actually extracting.")]
    public bool DryRun { get; init; }
}

sealed class ExtractCommand : AsyncCommand<ExtractSettings>
{
    public override async Task<int> ExecuteAsync(CommandContext context, ExtractSettings settings, CancellationToken cancellationToken)
    {
        var input = new FileInfo(settings.Input);
        if (!input.Exists)
        {
            AnsiConsole.MarkupLine($"[red]Input file not found[/]: {input.FullName}");
            return -1;
        }

        if (settings.DryRun)
        {
            AnsiConsole.MarkupLine("[yellow]Dry run mode - no files will be extracted.[/]");
        }

        var outputPath = settings.Output ?? Path.GetFileNameWithoutExtension(input.Name);
        var outputDir = new DirectoryInfo(outputPath);

        await using var stream = input.OpenRead();
        ResourceFork fork;
        try
        {
            fork = new ResourceFork(stream);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Failed to read resource fork[/]: {ex.Message}");
            return -1;
        }

        Regex? filterRegex = null;
        if (!string.IsNullOrEmpty(settings.Filter))
        {
            var pattern = "^" + Regex.Escape(settings.Filter).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            filterRegex = new Regex(pattern, RegexOptions.IgnoreCase);
        }

        IEnumerable<KeyValuePair<FourCharCode, List<ResourceListEntry>>> types = fork.Map.Types;
        if (!string.IsNullOrEmpty(settings.Type))
        {
            types = types.Where(kvp => TypeCodes.Matches(kvp.Key, settings.Type)).ToList();
        }

        int totalFiles = 0;
        long totalBytes = 0;

        foreach (var (type, entries) in types.OrderBy(kvp => kvp.Key.ToString()))
        {
            var filteredEntries = filterRegex != null
                ? entries.Where(e => filterRegex.IsMatch(e.GetName(fork))).ToList()
                : entries;

            if (filteredEntries.Count == 0)
                continue;

            var typeDir = Path.Combine(outputDir.FullName, SanitizeName(TypeCodes.Format(type)));

            if (!settings.DryRun)
            {
                Directory.CreateDirectory(typeDir);
            }

            foreach (var entry in filteredEntries)
            {
                var name = entry.GetName(fork);
                var fileName = string.IsNullOrEmpty(name)
                    ? $"{entry.ID}.bin"
                    : $"{entry.ID}_{SanitizeName(name)}.bin";
                var filePath = Path.Combine(typeDir, fileName);

                var data = fork.GetResourceData(entry);

                if (settings.DryRun)
                {
                    AnsiConsole.MarkupLine($"  [cyan]Would extract[/] '{Markup.Escape(TypeCodes.Format(type))}' ID {entry.ID} -> {Path.GetRelativePath(Directory.GetCurrentDirectory(), filePath)} ({data.Length:N0} bytes)");
                }
                else
                {
                    await File.WriteAllBytesAsync(filePath, data, cancellationToken);
                    AnsiConsole.MarkupLine($"  [green]Extracted[/] '{Markup.Escape(TypeCodes.Format(type))}' ID {entry.ID} -> {Path.GetRelativePath(Directory.GetCurrentDirectory(), filePath)} ({data.Length:N0} bytes)");
                }

                totalFiles++;
                totalBytes += data.Length;
            }
        }

        AnsiConsole.WriteLine();
        if (settings.DryRun)
        {
            AnsiConsole.MarkupLine($"[yellow]Dry run complete[/]: Would extract {totalFiles} resource(s), {totalBytes:N0} bytes.");
        }
        else
        {
            AnsiConsole.MarkupLine($"[green]Extraction complete[/]: {totalFiles} resource(s), {totalBytes:N0} bytes -> {outputDir.FullName}");
        }
        return 0;
    }

    private static string SanitizeName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        foreach (var invalidChar in invalidChars)
        {
            name = name.Replace(invalidChar, '_');
        }

        return name.Trim();
    }
}

static class TypeCodes
{
    /// <summary>
    /// Formats a resource type for display. Control characters, such as the NULs in a type of 0x00000000, are written
    /// as escapes such as <c>\x00</c>, so that every type shows as four visible characters or escapes.
    /// </summary>
    public static string Format(FourCharCode code)
    {
        Span<char> chars = stackalloc char[FourCharCode.Size];
        code.TryFormat(chars, out _);
        if (!chars.ContainsAnyInRange('\0', '\x1F') && !chars.Contains('\x7F'))
        {
            return new string(chars);
        }

        var builder = new StringBuilder(FourCharCode.Size * 4);
        foreach (char c in chars)
        {
            if (char.IsControl(c))
            {
                builder.Append($"\\x{(int)c:X2}");
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Determines whether a resource type is the one given on the command line, either as its four characters or as
    /// <see cref="Format"/> shows it.
    /// </summary>
    public static bool Matches(FourCharCode code, string? value) =>
        value is not null && (code.Equals(value) || Format(code) == value);
}
