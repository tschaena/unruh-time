namespace UnruhTime.Cli;

/// <summary>Plain-text table output for the console.</summary>
internal static class Table
{
    public static void Print(
        string[] headers,
        IEnumerable<string[]> rows,
        int[]? rightAligned = null,
        bool separatorBeforeLast = false)
    {
        var data = rows.ToList();
        if (data.Count == 0)
        {
            Console.WriteLine("(none)");
            return;
        }

        var right = new HashSet<int>(rightAligned ?? []);
        var widths = headers.Select((h, i) => Math.Max(h.Length, data.Max(r => r[i].Length))).ToArray();

        string Line(string[] cells) => string.Join("  ", cells.Select((c, i) => right.Contains(i) ? c.PadLeft(widths[i]) : c.PadRight(widths[i]))).TrimEnd();
        var rule = string.Join("  ", widths.Select(w => new string('-', w)));

        Console.WriteLine(Line(headers));
        Console.WriteLine(rule);
        for (var i = 0; i < data.Count; i++)
        {
            if (separatorBeforeLast && i == data.Count - 1 && data.Count > 1)
            {
                Console.WriteLine(rule);
            }

            Console.WriteLine(Line(data[i]));
        }
    }
}
