using System.Text.Json.Serialization;

namespace ClearBreak.Infrastructure.Eval;

public static class DocText
{
    public static DocView? Load(string name)
    {
        var resource = name switch
        {
            "model-card" => "MODEL_CARD.md",
            "register" => "RISK_REGISTER.md",
            _ => null
        };
        if (resource is null)
        {
            return null;
        }

        using var stream = typeof(DocText).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded doc '{resource}' was not found.");
        using var reader = new StreamReader(stream);
        var markdown = reader.ReadToEnd();
        return new DocView
        {
            Name = name,
            Blocks = Parse(markdown)
        };
    }

    public static IReadOnlyList<DocBlock> Parse(string markdown)
    {
        var blocks = new List<DocBlock>();
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;
        while (index < lines.Length)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                index++;
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                blocks.Add(new DocBlock { Type = "heading", Level = 3, Text = line[4..].Trim() });
                index++;
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                blocks.Add(new DocBlock { Type = "heading", Level = 2, Text = line[3..].Trim() });
                index++;
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                blocks.Add(new DocBlock { Type = "heading", Level = 1, Text = line[2..].Trim() });
                index++;
                continue;
            }

            if (line.StartsWith("|", StringComparison.Ordinal))
            {
                var table = new List<string>();
                while (index < lines.Length && lines[index].StartsWith('|'))
                {
                    table.Add(lines[index]);
                    index++;
                }

                blocks.Add(Table(table));
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                var items = new List<string>();
                while (index < lines.Length && lines[index].StartsWith("- ", StringComparison.Ordinal))
                {
                    items.Add(lines[index][2..].Trim());
                    index++;
                }

                blocks.Add(new DocBlock { Type = "list", Items = items });
                continue;
            }

            var paragraph = new List<string> { line.Trim() };
            index++;
            while (index < lines.Length &&
                !string.IsNullOrWhiteSpace(lines[index]) &&
                !lines[index].StartsWith('#') &&
                !lines[index].StartsWith('|') &&
                !lines[index].StartsWith("- ", StringComparison.Ordinal))
            {
                paragraph.Add(lines[index].Trim());
                index++;
            }

            blocks.Add(new DocBlock { Type = "paragraph", Text = string.Join(" ", paragraph) });
        }

        return blocks;
    }

    private static DocBlock Table(IReadOnlyList<string> lines)
    {
        var parsed = lines
            .Select(Cells)
            .Where(cells => cells.Count > 0 && !cells.All(cell => cell.All(character => character is '-' or ':')))
            .ToList();
        return new DocBlock
        {
            Type = "table",
            Header = parsed.Count > 0 ? parsed[0] : [],
            Rows = parsed.Skip(1).ToList()
        };
    }

    private static List<string> Cells(string line) =>
        line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToList();
}

public sealed class DocView
{
    public string Name { get; init; } = "";
    public IReadOnlyList<DocBlock> Blocks { get; init; } = [];
}

public sealed class DocBlock
{
    public string Type { get; init; } = "";
    public int Level { get; init; }
    public string? Text { get; init; }
    public IReadOnlyList<string>? Items { get; init; }
    public IReadOnlyList<string>? Header { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IReadOnlyList<string>>? Rows { get; init; }
}
