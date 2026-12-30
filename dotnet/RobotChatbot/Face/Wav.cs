namespace Chatbot;

internal static class Wav {
    /// <summary>The samples of a 24 kHz mono 16-bit WAV file</summary>
    public static byte[] Read24kMono(string path) {
        var data = File.ReadAllBytes(path);
        bool Is(int at, string tag) => at + 4 <= data.Length && System.Text.Encoding.ASCII.GetString(data, at, 4) == tag;
        if (!Is(0, "RIFF") || !Is(8, "WAVE")) {
            throw new InvalidDataException($"{path} is not a WAV file");
        }
        var formatOk = false;
        for (var at = 12; at + 8 <= data.Length;) {
            // Length is an unsigned 32-bit field. OpenAI's TTS writes 0xFFFFFFFF
            // as a "length unknown, read until EOF" marker (valid for streamed
            // WAV): treat anything that would run past the end as "to EOF".
            var raw = (uint)BitConverter.ToInt32(data, at + 4);
            var remaining = data.Length - at - 8;
            var length = raw == 0xFFFFFFFFu || raw > (uint)remaining ? remaining : (int)raw;
            if (Is(at, "fmt ")) {
                formatOk = BitConverter.ToInt16(data, at + 10) == 1 && BitConverter.ToInt32(data, at + 12) == 24000 &&
                           BitConverter.ToInt16(data, at + 22) == 16;
            } else if (Is(at, "data") && formatOk) {
                return data.AsSpan(at + 8, length & ~1).ToArray();
            }
            at += 8 + length + (length & 1);
        }
        throw new InvalidDataException($"{path}: need 24 kHz, mono, 16-bit audio");
    }
}
