// The prompt files: what the AI is told about who it is. Change them freely,
// then deploy again.
//
//   Prompts/default_rule.md     the default rules (language, greeting): first, and above everything else
//
// Optional, not in this sample. Add a file and it is used:
//
//   Prompts/*.md                more rules ("when asked X, say Y")
//   Prompts/Knowledge/*.md      facts the assistant should know
//   Prompts/Characters/<id>.md  one character's voice and manner; <id> is its folder in Characters
//
// A character file may start with a line for the voice, between two lines "---":
//   ---
//   voice: sage
//   ---

namespace Chatbot;

internal sealed record PromptBody(string Voice, string Text);

internal static class Prompts {
    public const string DefaultRuleFile = "default_rule.md";

    public static string Root => Path.Combine(AppContext.BaseDirectory, "Prompts");

    /// <summary>Prompts/default_rule.md, or empty</summary>
    public static string DefaultRule() {
        var path = Path.Combine(Root, DefaultRuleFile);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }

    /// <summary>Every other Prompts/*.md, in filename order</summary>
    public static string More() => Join(Files(Root)
        .Where(f => !Path.GetFileName(f).Equals(DefaultRuleFile, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Everything in Prompts/Knowledge, in filename order</summary>
    public static string Knowledge() => Join(Files(Path.Combine(Root, "Knowledge")));

    /// <summary>The prompt for the character with this id, or null</summary>
    public static PromptBody? Character(string id) {
        var path = Path.Combine(Root, "Characters", $"{id}.md");
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }

    /// <summary>Called at startup, so a typo in a filename shows early in the log</summary>
    public static void LogSummary() {
        var files = new[] { Root, Path.Combine(Root, "Knowledge"), Path.Combine(Root, "Characters") }
            .SelectMany(Files).Select(f => Path.GetRelativePath(Root, f)).ToList();
        Log.Write($"Prompts: {string.Join(", ", files)}");
        if (DefaultRule().Length == 0) {
            Log.Write($"Prompts/{DefaultRuleFile} is missing or empty");
        }
    }

    private static IEnumerable<string> Files(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, "*.md").Order(StringComparer.Ordinal) : [];

    private static string Join(IEnumerable<string> files) => string.Join("\n\n", files.Select(f => File.ReadAllText(f).Trim()));

    // Parses "---\nvoice: xxx\n---\nbody..." into voice and body. Without those
    // lines the voice is empty and the whole text is the body.
    private static PromptBody Parse(string text) {
        text = text.Replace("\r\n", "\n");
        var voice = "";
        var body = text;
        if (text.StartsWith("---\n", StringComparison.Ordinal)) {
            var end = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
            if (end > 0) {
                foreach (var line in text[4..end].Split('\n')) {
                    var colon = line.IndexOf(':');
                    if (colon > 0 && line[..colon].Trim() == "voice") {
                        voice = line[(colon + 1)..].Trim();
                    }
                }
                body = text[(end + 5)..];
            }
        }
        return new PromptBody(voice, body.Trim());
    }
}
