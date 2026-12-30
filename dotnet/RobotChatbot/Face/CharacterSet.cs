// One character's clips, opened and ready to play

namespace Chatbot;

internal sealed class CharacterSet : IDisposable {
    public CharacterFile Info { get; }
    public Dictionary<string, MotionJpeg> Clips { get; }
    public Dictionary<string, Previews> Previews { get; } = new();
    public MotionJpeg? Talk { get; }
    public int TalkFrom { get; }
    public int TalkTo { get; }
    /// <summary>For each picture of "talk" up to TalkTo: is her mouth clearly open? Null without previews</summary>
    public bool[]? MouthOpen { get; }

    private CharacterSet(string folder, int displayWidth, int displayHeight) {
        this.Info = CharacterFile.Load(folder);
        // The character does not need to match the display: smaller characters
        // are centered on a black background by the face player, bigger ones
        // are rejected because we do not downscale pictures at play time.
        if (this.Info.Width > displayWidth || this.Info.Height > displayHeight) {
            throw new InvalidOperationException(
                $"the character is {this.Info.Width}x{this.Info.Height}, bigger than the {displayWidth}x{displayHeight} display");
        }
        this.Clips = Directory.GetFiles(folder, "*.mjpeg").ToDictionary(
            path => Path.GetFileNameWithoutExtension(path), path => new MotionJpeg(path));
        if (!this.Clips.ContainsKey("idle")) {
            throw new InvalidDataException($"no idle.mjpeg in {folder}");
        }
        foreach (var (name, clip) in this.Clips) {
            if (global::Chatbot.Previews.Load(folder, name, clip.Count) is { } found) {
                this.Previews[name] = found;
            }
        }
        this.Talk = this.Clips.GetValueOrDefault("talk");
        if (this.Talk is not null) {
            this.TalkTo = this.Info.TalkTo > 0 ? Math.Min(this.Info.TalkTo, this.Talk.Count - 1) : this.Talk.Count - 1;
            this.TalkFrom = Math.Clamp(this.Info.TalkFrom, 0, this.TalkTo);
            if (this.Previews.TryGetValue("talk", out var previews)) {
                var mouth = previews.Mouth(this.TalkTo);
                var half = mouth.Max() / 2;
                this.MouthOpen = Array.ConvertAll(mouth, m => m >= half);
            }
        }
    }

    public static CharacterSet Load(string folder, int width, int height) => new(folder, width, height);

    public void Dispose() {
        foreach (var clip in this.Clips.Values) {
            clip.Dispose();
        }
    }
}
