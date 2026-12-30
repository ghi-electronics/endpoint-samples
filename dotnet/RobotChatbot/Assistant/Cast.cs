// The assistants on this device, one shown at a time. Each has its own
// character folder (made by CharacterBuild/make-character.ps1 into Characters and shipped
// inside the program, so every deploy carries them all); they share the
// memory and the schedules. Settings.Character is the one shown every time the
// program starts.

namespace Chatbot;

/// <summary>One assistant: its character folder, name, voice, and how it behaves.
/// <see cref="Prompt"/> is the full text from Prompts/Characters/&lt;id&gt;.md if present,
/// else empty; <see cref="About"/> is the short text from the character folder.</summary>
internal sealed record Persona(string Id, string Folder, string Name, string Voice, string About, string Prompt);

internal sealed class Cast {
    public IReadOnlyList<Persona> All { get; }
    public Persona Active { get; private set; }

    /// <summary>Another assistant was chosen</summary>
    public event Action<Persona>? Changed;

    public Cast(IReadOnlyList<Persona> all) {
        this.All = all;
        this.Active = all[0];
    }

    /// <summary>
    /// Folders whose name contains this are NOT loaded as a switchable persona:
    /// the app shows one briefly at startup (while waiting for the network), then
    /// swaps to the first real persona. See WaitingFolder.
    /// </summary>
    private const string WaitingMarker = "waiting";

    // The characters shipped inside the program (Characters, copied by the
    // csproj). Nothing else on the board is used: a deploy brings them all.
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "Characters");

    // Character folders (with idle.mjpeg) under root, sorted; waiting ones in or out
    private static string[] Characters(string root, bool waiting) =>
        !Directory.Exists(root) ? Array.Empty<string>()
            : Directory.GetDirectories(root)
                .Where(f => Path.GetFileName(f).Contains(WaitingMarker, StringComparison.OrdinalIgnoreCase) == waiting)
                .Where(f => File.Exists(Path.Combine(f, "idle.mjpeg")))
                .Order(StringComparer.Ordinal).ToArray();

    /// <summary>The optional "please wait" character folder, or null if there is none</summary>
    public static string? WaitingFolder() => Characters(Folder, waiting: true).FirstOrDefault();

    /// <summary>
    /// Every character shipped with the program, Settings.Character first.
    /// Each persona's voice comes from the "voice:" line of
    /// Prompts/Characters/&lt;id&gt;.md; without it, from the settings.
    /// </summary>
    public static Cast Load(Settings settings) {
        var folders = Characters(Folder, waiting: false)
            .OrderBy(f => Path.GetFileName(f) != Settings.Character).ToArray();     // stable: the others stay sorted
        if (folders.Length == 0) {
            throw new InvalidOperationException($"No characters in {Folder}: run make-character, then build again");
        }
        if (Path.GetFileName(folders[0]) != Settings.Character) {
            Log.Write($"No character \"{Settings.Character}\" in {Folder} (Character in Settings.cs): showing {Path.GetFileName(folders[0])}");
        }
        var all = new List<Persona>();
        foreach (var folder in folders) {
            var name = $"assistant {all.Count + 1}";     // for the log
            var about = "";
            try {
                var file = CharacterFile.Load(folder);
                if (!string.IsNullOrWhiteSpace(file.Title)) {
                    name = file.Title.Trim();
                }
                about = file.About.Trim();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) {
                Log.Write($"Character {folder}: {e.Message}");
            }
            var id = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            var prompt = Prompts.Character(id);
            var voice = !string.IsNullOrWhiteSpace(prompt?.Voice) ? prompt!.Voice : settings.Voice;
            all.Add(new Persona(id, folder, name, voice, about, prompt?.Text ?? ""));
        }
        return new Cast(all);
    }

    /// <summary>The assistant meant by a name, "the other one", "the next one" or a number; null if unclear</summary>
    public Persona? Find(string wanted) {
        wanted = wanted.Trim();
        var named = this.All.FirstOrDefault(p => p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                                                 p.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (named is not null) {
            return named;
        }
        if (wanted.Length == 0 || wanted.Equals("other", StringComparison.OrdinalIgnoreCase) || wanted.Equals("next", StringComparison.OrdinalIgnoreCase)) {
            var at = this.All.ToList().IndexOf(this.Active);
            return this.All[(at + 1) % this.All.Count];
        }
        return int.TryParse(wanted, out var number) && number >= 1 && number <= this.All.Count ? this.All[number - 1] : null;
    }

    public void Activate(Persona persona) {
        this.Active = persona;
        this.Changed?.Invoke(persona);
    }
}
