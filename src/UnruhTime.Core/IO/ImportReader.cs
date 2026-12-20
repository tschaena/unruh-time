using System.Globalization;
using System.Text.Json;

namespace UnruhTime.Core.IO;

/// <summary>
/// A task of an import file. <paramref name="Tags"/> are added to the task's tags (never removed); null or
/// empty leaves the tags unchanged.
/// </summary>
public sealed record ImportTask(string Name, TimeSpan? Planned, string? Description, IReadOnlyList<string>? Tags = null);

/// <summary>
/// Content of an import file: an optional target phase, the tasks, and whether the phase should become the
/// default phase (JSON <c>"default": true</c>).
/// </summary>
public sealed record ImportFile(string? Phase, IReadOnlyList<ImportTask> Tasks, bool MakeDefault = false);

/// <summary>Reads task lists from JSON or CSV (see SPEC.md, section 4.1).</summary>
public static class ImportReader
{
    public static ImportFile ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new UnruhException($"File not found: {path}");
        }

        var text = File.ReadAllText(path);
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".json" => ParseJson(text),
            ".csv" or ".txt" => ParseCsv(text),
            var ext => throw new UnruhException($"Unsupported file type '{ext}'. Use .json or .csv."),
        };
    }

    /// <summary>
    /// Parses pasted text (e.g. from the clipboard): JSON if it starts with <c>{</c> or <c>[</c>, otherwise CSV.
    /// </summary>
    public static ImportFile Parse(string text)
    {
        var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            throw new UnruhException("There is no text to import.");
        }

        return trimmed[0] is '{' or '[' ? ParseJson(trimmed) : ParseCsv(trimmed);
    }

    public static ImportFile ParseJson(string text)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        }
        catch (JsonException ex)
        {
            throw new UnruhException($"Invalid JSON: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            string? phase = null;
            var makeDefault = false;
            JsonElement tasks;

            switch (root.ValueKind)
            {
                case JsonValueKind.Array:
                    tasks = root;
                    break;
                case JsonValueKind.Object:
                    if (TryGet(root, "phase", out var p))
                    {
                        phase = p.ValueKind switch
                        {
                            JsonValueKind.String => p.GetString(),
                            JsonValueKind.Object when TryGet(p, "name", out var n) && n.ValueKind == JsonValueKind.String => n.GetString(),
                            JsonValueKind.Null => null,
                            _ => throw new UnruhException("JSON: 'phase' must be a string or an object with 'name'."),
                        };

                        if (p.ValueKind == JsonValueKind.Object && TryGet(p, "default", out var pd))
                        {
                            makeDefault = ReadBool(pd, "phase.default");
                        }
                    }

                    if (TryGet(root, "default", out var d))
                    {
                        makeDefault |= ReadBool(d, "default");
                    }

                    if (!TryGet(root, "tasks", out tasks) || tasks.ValueKind != JsonValueKind.Array)
                    {
                        throw new UnruhException("JSON: expected a 'tasks' array.");
                    }

                    break;
                default:
                    throw new UnruhException("JSON: expected an object with 'tasks' or an array of tasks.");
            }

            var result = new List<ImportTask>();
            var index = 0;
            foreach (var t in tasks.EnumerateArray())
            {
                index++;
                result.Add(ParseJsonTask(t, index));
            }

            return Validate(new ImportFile(string.IsNullOrWhiteSpace(phase) ? null : phase.Trim(), result, makeDefault));
        }
    }

    public static ImportFile ParseCsv(string text)
    {
        var records = Csv.Read(text);
        if (records.Count == 0)
        {
            throw new UnruhException("CSV: the file is empty.");
        }

        var header = records[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        var nameCol = Array.IndexOf(header, "name");
        if (nameCol < 0)
        {
            throw new UnruhException("CSV: a 'name' column is required.");
        }

        var plannedCol = Array.FindIndex(header, h => h is "planned" or "planned_hours");
        var descriptionCol = Array.IndexOf(header, "description");
        var phaseCol = Array.IndexOf(header, "phase");
        var tagsCol = Array.IndexOf(header, "tags");

        var tasks = new List<ImportTask>();
        var phases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < records.Count; i++)
        {
            var row = records[i];
            var line = i + 1;
            string? Cell(int col) => col >= 0 && col < row.Length && !string.IsNullOrWhiteSpace(row[col]) ? row[col].Trim() : null;

            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var name = Cell(nameCol) ?? throw new UnruhException($"CSV line {line}: 'name' is empty.");
            TimeSpan? planned = null;
            if (Cell(plannedCol) is { } plannedText)
            {
                planned = Duration.TryParse(plannedText, out var value)
                    ? value
                    : throw new UnruhException($"CSV line {line}: invalid planned time '{plannedText}'.");
            }

            if (Cell(phaseCol) is { } phase)
            {
                phases.Add(phase);
            }

            tasks.Add(new ImportTask(name, planned, Cell(descriptionCol), ParseTags(Cell(tagsCol), $"CSV line {line}")));
        }

        if (phases.Count > 1)
        {
            throw new UnruhException("CSV: all rows must have the same phase. Import one phase per file.");
        }

        return Validate(new ImportFile(phases.SingleOrDefault(), tasks));
    }

    private static ImportTask ParseJsonTask(JsonElement t, int index)
    {
        if (t.ValueKind == JsonValueKind.String)
        {
            return new ImportTask(t.GetString()!, null, null);
        }

        if (t.ValueKind != JsonValueKind.Object)
        {
            throw new UnruhException($"JSON task #{index}: expected an object.");
        }

        if (!TryGet(t, "name", out var n) || n.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(n.GetString()))
        {
            throw new UnruhException($"JSON task #{index}: 'name' is required.");
        }

        var name = n.GetString()!.Trim();
        TimeSpan? planned = null;
        if (TryGet(t, "planned", out var p) || TryGet(t, "planned_hours", out p))
        {
            planned = p.ValueKind switch
            {
                JsonValueKind.Number => Duration.Parse(p.GetDouble().ToString(CultureInfo.InvariantCulture)),
                JsonValueKind.String when string.IsNullOrWhiteSpace(p.GetString()) => null,
                JsonValueKind.String => Duration.TryParse(p.GetString(), out var v)
                    ? v
                    : throw new UnruhException($"JSON task '{name}': invalid planned time '{p.GetString()}'."),
                JsonValueKind.Null => null,
                _ => throw new UnruhException($"JSON task '{name}': 'planned' must be a string or a number."),
            };
        }

        string? description = null;
        if (TryGet(t, "description", out var d) && d.ValueKind == JsonValueKind.String)
        {
            description = d.GetString();
        }

        IReadOnlyList<string>? tags = null;
        if (TryGet(t, "tags", out var g))
        {
            tags = g.ValueKind switch
            {
                JsonValueKind.String => ParseTags(g.GetString(), $"JSON task '{name}'"),
                JsonValueKind.Array => ParseTags(
                    string.Join(' ', g.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String
                        ? x.GetString()
                        : throw new UnruhException($"JSON task '{name}': 'tags' must be strings."))),
                    $"JSON task '{name}'"),
                JsonValueKind.Null => null,
                _ => throw new UnruhException($"JSON task '{name}': 'tags' must be a list of strings."),
            };
        }

        return new ImportTask(name, planned, string.IsNullOrWhiteSpace(description) ? null : description.Trim(), tags);
    }

    /// <summary>Tags separated by spaces or commas, with or without a leading #.</summary>
    private static IReadOnlyList<string>? ParseTags(string? text, string where)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return text.Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(Services.TagService.NormalizeName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (UnruhException ex)
        {
            throw new UnruhException($"{where}: {ex.Message}");
        }
    }

    private static bool ReadBool(JsonElement value, string name) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False or JsonValueKind.Null => false,
        _ => throw new UnruhException($"JSON: '{name}' must be true or false."),
    };

    private static ImportFile Validate(ImportFile file)
    {
        var duplicate = file.Tasks
            .GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new UnruhException($"The task '{duplicate.Key}' appears more than once in the file.");
        }

        return file;
    }

    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
