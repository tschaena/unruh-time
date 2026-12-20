using System.Text.Encodings.Web;
using System.Text.Json;
using UnruhTime.Core.IO;

namespace UnruhTime.Core.Services;

public enum ExportFormat { Csv, Json }

/// <summary>Exports tasks (with planned/actual) or time slices of a phase as CSV or JSON (SPEC.md, 4.2).</summary>
public sealed class ExportService(ReportService reports, TrackingService tracking, TaskService tasks, TagService tags, TimeProvider clock)
{
    private static readonly string[] TaskFields =
        ["phase", "name", "description", "planned_hours", "actual_hours", "difference_hours", "status", "tags"];

    private static readonly string[] SliceFields =
        ["phase", "task", "start", "end", "duration_hours", "note"];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Tasks(long phaseId, ExportFormat format)
    {
        var report = reports.ForPhase(phaseId);
        var tagsByTask = tags.TagsByTask();
        var rows = report.Rows.Select(r => new string?[]
        {
            report.Phase.Name,
            r.Task.Name,
            r.Task.Description,
            r.Planned is { } p ? Duration.FormatHours(p) : null,
            Duration.FormatHours(r.Actual),
            r.Difference is { } d ? Duration.FormatHours(d) : null,
            r.Task.State.ToString().ToLowerInvariant(),
            tagsByTask.TryGetValue(r.Task.Id, out var taskTags) ? string.Join(' ', taskTags.Select(g => g.Name)) : null,
        }).ToList();
        return Render(TaskFields, rows, format, numericFields: ["planned_hours", "actual_hours", "difference_hours"], listFields: ["tags"]);
    }

    public string Slices(long phaseId, ExportFormat format)
    {
        var now = clock.GetUtcNow();
        var report = reports.ForPhase(phaseId);
        var names = tasks.List(phaseId, includeArchived: true).ToDictionary(t => t.Id, t => t.Name);
        var rows = tracking.SlicesOfPhase(phaseId).Select(e => new string?[]
        {
            report.Phase.Name,
            names[e.TaskId],
            Local(e.Start),
            e.End is { } end ? Local(end) : null,
            Duration.FormatHours(e.DurationAt(now)),
            e.Note,
        }).ToList();
        return Render(SliceFields, rows, format, numericFields: ["duration_hours"], listFields: []);
    }

    /// <summary>
    /// Hours per local calendar week (Monday) for the given tags: <c>week, &lt;one column per tag&gt;, no_tag_hours,
    /// total_hours</c>. A task with several tags counts for each of them; <c>total_hours</c> is the overall time.
    /// </summary>
    public string TagStats(IReadOnlyCollection<long> tagIds, int weeks, ExportFormat format)
        => TagStats(tags.Weekly(tagIds, weeks), format);

    /// <summary><see cref="TagStats(IReadOnlyCollection{long}, int, ExportFormat)"/> for the time between two local days.</summary>
    public string TagStats(IReadOnlyCollection<long> tagIds, DateOnly from, DateOnly to, ExportFormat format)
        => TagStats(tags.Weekly(tagIds, from, to), format);

    private static string TagStats(TagWeekly report, ExportFormat format)
    {
        string[] fields = ["week", .. report.Series.Select(s => s.Tag.Name), "no_tag_hours", "total_hours"];
        var rows = report.Weeks.Select((week, i) => new string?[] { week.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }
            .Concat(report.Series.Select(s => Duration.FormatHours(s.PerWeek[i])))
            .Append(Duration.FormatHours(report.Untagged[i]))
            .Append(Duration.FormatHours(report.Total[i]))
            .ToArray()).ToList();
        return Render(fields, rows, format, numericFields: fields[1..], listFields: []);
    }

    private string Local(DateTimeOffset value)
        => TimeZoneInfo.ConvertTime(value, clock.LocalTimeZone).ToString("yyyy-MM-dd'T'HH:mm:sszzz");

    /// <param name="listFields">Fields holding space-separated words: one CSV cell, a JSON array.</param>
    private static string Render(string[] fields, List<string?[]> rows, ExportFormat format, string[] numericFields, string[] listFields)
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
                    : listFields.Contains(fields[i])
                        ? row[i]?.Split(' ') ?? []
                        : row[i];
            }

            return obj;
        });
        return JsonSerializer.Serialize(objects, Json) + Environment.NewLine;
    }
}
