// Says the recorded sentences (Replies.cs) on the sound card's speaker. A
// clip is read from Voice/ when it is said, never kept in memory.

using GHIElectronics.Endpoint.Devices.Sound;

namespace VoiceControl;

internal sealed class Voice {
    /// <summary>The recordings' format: OpenAI speech, 24 kHz mono 16-bit</summary>
    public const int SampleRate = 24000;

    private readonly SoundPlayback playback;

    /// <param name="playback">opened at <see cref="SampleRate"/>, mono, and started</param>
    public Voice(SoundPlayback playback) => this.playback = playback;

    /// <summary>Queues a sentence and returns at once; false when it was never recorded</summary>
    public bool Say(Reply reply) {
        var file = Path.Combine(AppContext.BaseDirectory, reply.File);
        if (!File.Exists(file)) {
            Console.WriteLine($"(no recording of \"{reply.Text}\": run make-voice.cmd on the PC, then deploy again)");
            return false;
        }
        Console.WriteLine($"Says: {reply.Text}");
        this.playback.Write(Pcm(file));
        return true;
    }

    /// <summary>The samples of a 24 kHz mono 16-bit WAV file</summary>
    private static byte[] Pcm(string path) {
        var data = File.ReadAllBytes(path);
        bool Is(int at, string tag) => at + 4 <= data.Length && System.Text.Encoding.ASCII.GetString(data, at, 4) == tag;
        if (!Is(0, "RIFF") || !Is(8, "WAVE")) {
            throw new InvalidDataException($"{path} is not a WAV file");
        }
        var formatOk = false;
        for (var at = 12; at + 8 <= data.Length;) {
            // A length that runs past the end means "to the end of the file"
            var raw = (uint)BitConverter.ToInt32(data, at + 4);
            var remaining = data.Length - at - 8;
            var length = raw > (uint)remaining ? remaining : (int)raw;
            if (Is(at, "fmt ")) {
                formatOk = BitConverter.ToInt16(data, at + 8) == 1 && BitConverter.ToInt16(data, at + 10) == 1 &&
                           BitConverter.ToInt32(data, at + 12) == SampleRate && BitConverter.ToInt16(data, at + 22) == 16;
            } else if (Is(at, "data") && formatOk) {
                return data.AsSpan(at + 8, length & ~1).ToArray();
            }
            at += 8 + length + (length & 1);
        }
        throw new InvalidDataException($"{path}: need 24 kHz, mono, 16-bit audio");
    }
}
