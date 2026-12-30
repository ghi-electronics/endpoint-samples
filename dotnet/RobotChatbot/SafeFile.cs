// Writes a file so that a power cut can never leave it half written. The
// bytes go to a temporary file first, which is flushed all the way to the SD
// card before it replaces the old file. If the power goes in the middle, the
// old file (or no file) is left, never a broken one. This matters most on the
// config partition: it is FAT, which has no journal, so a cut write there can
// leave an empty file behind.

using System.Text;

namespace Chatbot;

internal static class SafeFile {
    public static void WriteAllText(string path, string text) => WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

    public static void WriteAllBytes(string path, byte[] bytes) {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
