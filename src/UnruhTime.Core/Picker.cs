namespace UnruhTime.Core;

/// <summary>
/// What the user typed into the task picker: "Fix login ~2h @10:30" → query "Fix login",
/// planned 2h, start at 10:30 today.
/// </summary>
public sealed record PickerInput(string Query, TimeSpan? Planned, DateTimeOffset? At, string? Error)
{
    public static PickerInput Parse(string text, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var words = new List<string>();
        TimeSpan? planned = null;
        DateTimeOffset? at = null;
        string? error = null;

        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length > 1 && token[0] == '~')
            {
                if (Duration.TryParse(token[1..], out var p))
                {
                    planned = p;
                }
                else
                {
                    error = $"'{token}' is not a valid estimate (e.g. ~2h30m, ~90m).";
                }
            }
            else if (token.Length > 1 && token[0] == '@')
            {
                if (TimeInput.TryParse(token[1..], nowUtc, zone, out var t))
                {
                    at = t;
                }
                else
                {
                    error = $"'{token}' is not a valid start time (e.g. @10:30 or @-15m).";
                }
            }
            else
            {
                words.Add(token);
            }
        }

        if (at > nowUtc)
        {
            error = "The start time must not be in the future.";
        }

        return new PickerInput(string.Join(' ', words), planned, at, error);
    }
}

/// <summary>Ranks task names against a search text. Higher is better; null means no match.</summary>
public static class TaskMatcher
{
    public const int Exact = 1000;
    public const int Prefix = 800;
    public const int WordPrefix = 600;
    public const int AllWords = 500;
    public const int Contains = 400;
    public const int Subsequence = 200;

    public static int? Score(string name, string query)
    {
        var n = name.Trim().ToLowerInvariant();
        var q = query.Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            return 0;
        }

        if (n == q)
        {
            return Exact;
        }

        if (n.StartsWith(q, StringComparison.Ordinal))
        {
            return Prefix;
        }

        var words = n.Split([' ', '-', '_', '/', '.', ',', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal)))
        {
            return WordPrefix;
        }

        var queryWords = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (queryWords.Length > 1 && queryWords.All(qw => words.Any(w => w.StartsWith(qw, StringComparison.Ordinal))))
        {
            return AllWords;
        }

        if (n.Contains(q, StringComparison.Ordinal))
        {
            return Contains;
        }

        // characters in order, e.g. "stp" → "settings page"; fewer gaps rank higher
        var gaps = 0;
        var i = 0;
        var last = -1;
        foreach (var c in q.Where(c => c != ' '))
        {
            i = n.IndexOf(c, i);
            if (i < 0)
            {
                return null;
            }

            if (last >= 0 && i != last + 1)
            {
                gaps++;
            }

            last = i;
            i++;
        }

        return Subsequence - Math.Min(gaps * 10, 150);
    }
}
