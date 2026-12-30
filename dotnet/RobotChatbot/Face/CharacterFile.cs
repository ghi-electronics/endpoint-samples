// A character folder, made on the PC by make-character:
//
//   <clip>.mjpeg     a video as JPEG pictures one after another: idle and talk,
//                    optionally idle2, smile, thinking
//   <clip>.thumb     small gray copies of its pictures (see Previews.cs)
//   character.json   how fast to play the clips, which part of "talk" is spoken,
//                    and optionally the assistant's name (may be left out)

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chatbot;

internal sealed class CharacterFile {
    public const string FileName = "character.json";

    public string Name { get; set; } = "";
    /// <summary>The name the assistant goes by (from about.txt); empty: a default one</summary>
    public string Title { get; set; } = "";
    /// <summary>How the assistant behaves, in a sentence or two (from about.txt)</summary>
    public string About { get; set; } = "";
    public int Width { get; set; } = 240;
    public int Height { get; set; } = 240;
    public int Fps { get; set; } = 24;
    /// <summary>The first and last picture of "talk" in which she speaks (0 and 0: all of it)</summary>
    public int TalkFrom { get; set; }
    public int TalkTo { get; set; }

    public static CharacterFile Load(string folder) {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) {
            return new CharacterFile { Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) };
        }
        var file = JsonSerializer.Deserialize(File.ReadAllText(path), CharacterJson.Default.CharacterFile)
                   ?? throw new InvalidDataException($"{FileName} is empty");
        if (file.Fps is < 1 or > 60) {
            throw new InvalidDataException($"{FileName}: {file.Fps} pictures a second is not possible");
        }
        return file;
    }
}

// Source-generated JSON (works with Native AOT)
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CharacterFile))]
internal partial class CharacterJson : JsonSerializerContext {
}
