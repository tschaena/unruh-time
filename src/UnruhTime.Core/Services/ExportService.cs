using System.Text.Encodings.Web;
using System.Text.Json;
using UnruhTime.Core.IO;

namespace UnruhTime.Core.Services;

public enum ExportFormat { Csv, Json }

/// <summary>Exports tasks (with planned/actual) or time entries of a phase as CSV or JSON (SPEC.md, 4.2).</summary>
public sealed class ExportService(ReportService reports, TrackingService tracking, TaskService tasks, TimeProvider clock)
{
    private static readonly string[] TaskFields =
        ["phase", "name", "description", "planned_hours", "actual_hours", "difference_hours", "status"];

    private static readonly string[] EntryFields =
        ["phase", "task", "start", "end", "duration_hours", "note"];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Tasks(long phaseId, ExportFormat format)
    {
        var report = reports.ForPhase(phaseId);
        var rows = report.Rows.Select(r => new string?[]
        {
            report.Phase.Name,
            r.Task.Name,
            r.Task.Description,
            r.Planned is { } p ? Duration.FormatHours(p) : null,
            Duration.FormatHours(r.Actual),
            r.Difference is { } d ? Duration.FormatHours(d) : null,
            r.Task.State.ToString().ToLowerInvariant(),
        }).ToList();
        return Render(TaskFields, rows, format, numericFields: ["planned_hours", "actual_hours", "difference_hours"]);
    }

    public string Entries(long phaseId, ExportFormat format)
    {
        var now = clock.GetUtcNow();
        var report = reports.ForPhase(phaseId);
        var names = tasks.List(phaseId, includeArchived: true).ToDictionary(t => t.Id, t => t.Name);
        var rows = tracking.EntriesOfPhase(phaseId).Select(e => new string?[]
        {
            report.Phase.Name,
            names[e.TaskId],
            Local(e.Start),
            e.End is { } end ? Local(end) : null,
            Duration.FormatHours(e.DurationAt(now)),
            e.Note,
        }).ToList();
        return Render(EntryFields, rows, format, numericFields: ["duration_hours"]);
    }

    private string Local(DateTimeOffset value)
        => TimeZoneInfo.ConvertTime(value, clock.LocalTimeZone).ToString("yyyy-MM-dd'T'HH:mm:sszzz");

    private static string Render(string[] fields, List<string?[]> rows, ExportFormat format, string[] numericFields)
    {
        if (format == ExportFormat.Csv)
        {
            return Csv.Write(new[] { (IReadOnlyList<string?>)fields }.Concat(rows));
        }

        var objects = rows.Select(row =>
        {
            var obj = new Dictionary<string, object?>();
            for (var i = 0; i < fields.Length; i++)
            {
                obj[fields[i]] = numericFields.Contains(fields[i]) && row[i] is { } n
                    ? decimal.Parse(n, System.Globalization.CultureInfo.InvariantCulture)
                    : row[i];
            }

            return obj;
        });
        return JsonSerializer.Serialize(objects, Json) + Environment.NewLine;
    }
}
