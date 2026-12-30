// What she remembers, as text files a person can read and edit:
//
//   memory.md                  who she is, links, things to remember
//   schedule_2026-11-29.md     one day's tasks: "- 09:30 Clean up the house"
//                              (a task without a time follows the one above it)
//   history_2026-11-28.md      what was said that day
//
// Every change is on the card before the call returns, and a power cut during
// a change leaves the old file.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Chatbot;

internal sealed record ScheduleTask(TimeOnly? Time, string Text) {
    public override string ToString() => this.Time is { } t ? $"{t:HH\\:mm} {this.Text}" : this.Text;
}

internal sealed partial class MemoryStore {
    private const string FactsHeading = "## Things to remember";
    private const string DefaultMemory = """
        # Memory

        ## Links
        - GHI Electronics community forum (news, latest posts): https://forums.ghielectronics.com/

        ## Things to remember
        """;

    private readonly string folder;
    private readonly object gate = new();

    public MemoryStore(string folder) {
        this.folder = folder;
        Directory.CreateDirectory(folder);
        if (!File.Exists(this.MemoryPath)) {
            this.Save(this.MemoryPath, Lines(DefaultMemory));
        }
    }

    private string MemoryPath => Path.Combine(this.folder, "memory.md");
    private string SchedulePath(DateOnly date) => Path.Combine(this.folder, $"schedule_{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.md");
    private string HistoryPath(DateOnly date) => Path.Combine(this.folder, $"history_{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.md");

    // ---- memory.md

    public string Memory {
        get {
            lock (this.gate) {
                return File.ReadAllText(this.MemoryPath);
            }
        }
    }

    /// <summary>The web links in memory.md: the only sites she may open</summary>
    public IReadOnlyList<Uri> Links => LinkPattern().Matches(this.Memory)
        .Select(m => Uri.TryCreate(m.Value.TrimEnd('.', ',', ';'), UriKind.Absolute, out var uri) ? uri : null)
        .OfType<Uri>().ToList();

    public void Remember(string fact) {
        lock (this.gate) {
            var lines = File.ReadAllLines(this.MemoryPath).ToList();
            var heading = lines.FindIndex(l => l.Trim() == FactsHeading);
            if (heading < 0) {
                lines.Add("");
                lines.Add(FactsHeading);
                heading = lines.Count - 1;
            }
            var end = heading + 1;
            while (end < lines.Count && !lines[end].StartsWith('#')) {
                end++;
            }
            while (end > heading + 1 && string.IsNullOrWhiteSpace(lines[end - 1])) {
                end--;
            }
            lines.Insert(end, "- " + OneLine(fact));
            this.Save(this.MemoryPath, lines);
        }
    }

    // ---- schedules

    /// <summary>A day's tasks, in the file's order (empty: nothing planned)</summary>
    public List<ScheduleTask> Schedule(DateOnly date) {
        lock (this.gate) {
            var path = this.SchedulePath(date);
            return File.Exists(path) ? File.ReadAllLines(path).Select(Parse).OfType<ScheduleTask>().ToList() : new();
        }
    }

    /// <summary>Adds a task: before the first later one, or at the end if it has no time</summary>
    public void AddTask(DateOnly date, ScheduleTask task) {
        lock (this.gate) {
            var path = this.SchedulePath(date);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var at = task.Time is { } time ? lines.FindIndex(l => Parse(l)?.Time > time) : -1;
            lines.Insert(at < 0 ? lines.Count : at, "- " + task with { Text = OneLine(task.Text) });
            this.Save(path, lines);
        }
    }

    public void RemoveTask(DateOnly date, ScheduleTask task) {
        lock (this.gate) {
            var path = this.SchedulePath(date);
            if (!File.Exists(path)) {
                return;
            }
            var lines = File.ReadAllLines(path).ToList();
            var at = lines.FindIndex(l => Parse(l) == task);
            if (at >= 0) {
                lines.RemoveAt(at);
                this.Save(path, lines);
            }
        }
    }

    private static ScheduleTask? Parse(string line) {
        var match = TaskPattern().Match(line);
        if (!match.Success) {
            return null;
        }
        TimeOnly? time = match.Groups[1].Success &&
                         TimeOnly.TryParseExact(match.Groups[1].Value, "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
        return new ScheduleTask(time, match.Groups[2].Value.Trim());
    }

    // ---- history

    public void AddHistory(DateTime when, string who, string text) {
        lock (this.gate) {
            using var file = new FileStream(this.HistoryPath(DateOnly.FromDateTime(when)), FileMode.Append, FileAccess.Write, FileShare.Read);
            file.Write(Encoding.UTF8.GetBytes($"{when.ToString("HH:mm", CultureInfo.InvariantCulture)} {who}: {OneLine(text)}\n"));
            file.Flush(flushToDisk: true);
        }
    }

    /// <summary>The last lines said, oldest first, each day under its date</summary>
    public string RecentHistory(int count) {
        lock (this.gate) {
            var result = new List<string>();
            foreach (var path in Directory.GetFiles(this.folder, "history_*.md").OrderDescending(StringComparer.Ordinal)) {
                var lines = File.ReadAllLines(path).Where(l => l.Length > 0).TakeLast(count).ToList();
                if (lines.Count == 0) {
                    continue;
                }
                result.InsertRange(0, lines.Prepend(Path.GetFileNameWithoutExtension(path)["history_".Length..] + ":"));
                count -= lines.Count;
                if (count <= 0) {
                    break;
                }
            }
            return string.Join('\n', result);
        }
    }

    // ---- writing

    private static string OneLine(string text) => string.Join(' ', text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static IEnumerable<string> Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    // A new file beside the old one, on the card, then renamed over it
    private void Save(string path, IEnumerable<string> lines) {
        var temporary = path + ".new";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write)) {
            file.Write(Encoding.UTF8.GetBytes(string.Join('\n', lines).TrimEnd('\n') + "\n"));
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    [GeneratedRegex(@"^\s*-\s+(?:(\d{1,2}:\d{2})\s+)?(.+)$")]
    private static partial Regex TaskPattern();

    [GeneratedRegex(@"https?://[^\s)>\]""']+")]
    private static partial Regex LinkPattern();
}
