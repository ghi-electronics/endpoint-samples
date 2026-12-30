// The chatbot's settings: /config/chatbot.json on the board, written with the
// defaults at the first start. /config is the part of the SD card a PC can
// open (the drive named ENDPOINT). The OpenAI API key is in openaikey.txt on
// the same drive: never in the code, and never in chatbot.json.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chatbot;

internal sealed class Settings {
    public const string Path = "/config/chatbot.json";

    /// <summary>Your own OpenAI API key: put the SD card in a PC and paste the key into this file</summary>
    public const string KeyPath = "/config/openaikey.txt";
    private const string KeyHint = "# Paste your OpenAI API key on the next line, save, and put the SD card back in the board.";

    /// <summary>From <see cref="KeyPath"/>; never read from or written to chatbot.json</summary>
    [JsonIgnore]
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-realtime-mini";
    public string Voice { get; set; } = "sage";
    /// <summary>How she sounds: added to the instructions, and used for the spoken fillers</summary>
    public string VoiceStyle { get; set; } =
        "Speak as a young woman with a cute, cheerful voice: bright, light and playful, a little higher pitched, smiling " +
        "as you speak. Sound natural and lively, not childish and not like a narrator.";
    public string TranscriptionModel { get; set; } = "gpt-4o-mini-transcribe";
    /// <summary>More instructions for the AI; the rules in Prompts/default_rule.md stand above them</summary>
    public string Instructions { get; set; } = "Keep answers short and natural, like a spoken conversation.";
    public int Volume { get; set; } = 80;
    /// <summary>Makes a quiet voice louder (dB), before the speaker's volume; 0: as it comes</summary>
    public double VoiceGainDb { get; set; } = 9;
    public double MicGainDb { get; set; } = 30;
    public bool EchoCancellation { get; set; } = true;
    /// <summary>
    /// Mute the microphone while she speaks, so her own voice can never interrupt
    /// her (the user waits until she finishes). Turn it off to talk over her;
    /// then set BargeInLevelDb so that her own echo does not interrupt her.
    /// </summary>
    public bool MuteWhileSpeaking { get; set; } = true;
    /// <summary>
    /// While she speaks, the microphone (after echo cancelling) must be at
    /// least this loud (dBFS) to reach OpenAI: the user talking over her, not
    /// her own echo. Used when MuteWhileSpeaking is off.
    /// </summary>
    public double BargeInLevelDb { get; set; } = -32;

    /// <summary>
    /// When her answer has not started this long (ms) after the user stopped
    /// talking, she says a filler ("let me think..."). 0 turns fillers off.
    /// </summary>
    public int FillerDelayMs { get; set; } = 1200;

    /// <summary>Silence (ms) that ends the user's turn: shorter answers sooner, longer lets the user pause</summary>
    public int EndOfTurnMs { get; set; } = 500;

    /// <summary>
    /// How sure OpenAI must be that it hears speech before the user's turn starts,
    /// 0 to 1 (OpenAI's default is 0.5). Higher ignores more room noise, but a
    /// quiet speaker must talk louder.
    /// </summary>
    public double SpeechThreshold { get; set; } = 0.6;

    /// <summary>OpenAI's far-field noise reduction on the microphone (a microphone across the room, not a headset)</summary>
    public bool NoiseReduction { get; set; } = true;

    /// <summary>
    /// She stays silent when what she heard was not someone talking to her
    /// (noise, coughing, mumbling, background chatter): the AI decides and calls
    /// ignore_noise instead of answering.
    /// </summary>
    public bool IgnoreNoise { get; set; } = true;

    /// <summary>Where her memory, schedules and conversation history are kept</summary>
    public string AssistantFolder { get; set; } = "/data/assistant";

    /// <summary>For her dates and reminders: an IANA name such as America/New_York or America/Los_Angeles</summary>
    public string TimeZone { get; set; } = "America/Detroit";

    /// <summary>She speaks up when a scheduled task's time comes</summary>
    public bool Reminders { get; set; } = true;

    /// <summary>Show her face on the display</summary>
    public bool Face { get; set; } = true;

    /// <summary>
    /// The face shown at the start: the name of a folder in Characters. To make
    /// your own, see CharacterBuild/how-to-make-your-own-character.md. Set here,
    /// not in chatbot.json: a new face needs a new F5 anyway.
    /// </summary>
    public const string Character = "mycharacter";

    /// <summary>What she says when an answer takes a moment (recorded in her voice the first time)</summary>
    public List<string> Fillers { get; set; } = ["Hmm, let me think.", "Let me see...", "Okay, one moment.", "Good question, let me think."];

    /// <summary>A chatbot.json that could not be read is kept here, so a hand edit is never lost</summary>
    public const string BrokenPath = "/config/chatbot.broken.json";

    /// <summary>
    /// Reads the settings (writes a template the first time) and the API key.
    /// Without a key she can only ask the user to wait.
    /// </summary>
    public static Settings Load() {
        var settings = Read();
        if (!File.Exists(KeyPath) || new FileInfo(KeyPath).Length == 0) {
            SafeFile.WriteAllText(KeyPath, KeyHint + "\r\n");     // CRLF: opened in Notepad on a PC
        }
        settings.ApiKey = ReadKey(KeyPath) ?? "";
        Log.Write(settings.ApiKey.Length > 0 ? $"OpenAI API key: from {KeyPath}"
            : $"No OpenAI API key: put it in {KeyPath} (on the SD card, with a PC)");
        return settings;
    }

    // chatbot.json, or the defaults when it is missing, empty (a power cut while
    // it was written) or not valid JSON (a typo made on a PC). In those cases a
    // fresh template is written so the next start is clean, and a file that had
    // something in it is kept as chatbot.broken.json first.
    private static Settings Read() {
        var text = File.Exists(Path) ? File.ReadAllText(Path) : "";
        if (!string.IsNullOrWhiteSpace(text)) {
            try {
                return JsonSerializer.Deserialize(text, SettingsJson.Default.Settings) ?? new Settings();
            }
            catch (JsonException e) {
                SafeFile.WriteAllText(BrokenPath, text);
                Log.Write($"{Path} is not valid JSON ({e.Message}). Kept it as {BrokenPath} and started again from the defaults");
            }
        }
        else if (File.Exists(Path)) {
            Log.Write($"{Path} was empty (the power was probably cut while it was written): using the defaults");
        }
        var settings = new Settings();
        SafeFile.WriteAllText(Path, JsonSerializer.Serialize(settings, SettingsJson.Default.Settings));
        Log.Write($"Wrote the settings template to {Path}");
        return settings;
    }

    // The first line that is not empty and not a # note; null if none
    private static string? ReadKey(string file) =>
        !File.Exists(file) ? null
            : File.ReadAllLines(file).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
}

// Source-generated JSON (works with Native AOT)
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsJson : JsonSerializerContext {
}

internal static class Log {
    private static readonly object Gate = new();

    public static void Write(string text) {
        lock (Gate) {
            Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
        }
    }
}
