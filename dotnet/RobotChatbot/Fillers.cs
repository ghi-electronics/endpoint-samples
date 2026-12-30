// Spoken fillers ("Hmm, let me think..."), so a slow answer never feels like
// silence. They are made once with OpenAI's speech service, in her voice, and
// kept on the board: after that they play at once, with no network and no
// cost. If her voice changes, they are made again.

using OpenAI.Audio;

namespace Chatbot;

internal sealed class Fillers {
    private const string Folder = "/data/chatbot/fillers";

    private readonly List<byte[]> clips = new();
    private readonly Random random = new();
    private byte[]? last;

    /// <summary>Loads the fillers, making the missing ones (needs the network the first time)</summary>
    public static async Task<Fillers> LoadAsync(Settings settings, CancellationToken stop) {
        var fillers = new Fillers();
        var voiceFolder = Path.Combine(Folder, settings.Voice);
        AudioClient? tts = null;
        foreach (var phrase in settings.Fillers) {
            var file = Path.Combine(voiceFolder, $"{Hash(phrase)}.pcm");
            if (!File.Exists(file) || new FileInfo(file).Length == 0) {
                try {
                    tts ??= new AudioClient("gpt-4o-mini-tts", settings.ApiKey);
                    var speech = await tts.GenerateSpeechAsync(phrase, new GeneratedSpeechVoice(settings.Voice),
                        new SpeechGenerationOptions {
                            ResponseFormat = GeneratedSpeechFormat.Pcm,   // 24 kHz, 16-bit, mono
                            Instructions = settings.VoiceStyle + " Casual and warm, thinking aloud in a conversation, not reading.",
                        }, stop);
                    Directory.CreateDirectory(voiceFolder);
                    SafeFile.WriteAllBytes(file, speech.Value.ToArray());
                    Log.Write($"(filler made: \"{phrase}\")");
                }
                catch (Exception e) when (e is not OperationCanceledException) {
                    Log.Write($"(filler \"{phrase}\" not made: {e.Message})");
                    continue;
                }
            }
            fillers.clips.Add(await File.ReadAllBytesAsync(file, stop));
        }
        return fillers;
    }

    /// <summary>A filler, never the same twice in a row; null if there is none</summary>
    public byte[]? Pick() {
        if (this.clips.Count == 0) {
            return null;
        }
        var choices = this.clips.Count > 1 ? this.clips.Where(c => c != this.last).ToList() : this.clips;
        this.last = choices[this.random.Next(choices.Count)];
        return this.last;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..8];
}
