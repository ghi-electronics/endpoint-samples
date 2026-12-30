// Her face on the screen, from video clips. Idle clips follow each other; an
// expression asked for with Play comes next, then idle again. While she can be
// heard, the "talk" clip plays, back and forth over its spoken part. It starts
// a few pictures before the sound, so that her mouth is open when her voice is
// heard, from the picture that looks most like the one on the screen, with a
// short blend, and returns in the same way. Every clip begins and ends on the same pose, so any clip
// can follow any other. Switch changes to another character with a blend.

using System.Diagnostics;
using System.Runtime.InteropServices;
using GHIElectronics.Endpoint.Devices.Display;
using GHIElectronics.Endpoint.Drawing;

namespace Chatbot;

internal sealed class FacePlayer : IDisposable {
    // The picture is on the screen about this long after the sound's position is read
    private const int Lead = 48000 * 40 / 1000;
    private const int BlendPictures = 4;     // into and out of talking
    private const int SwitchPictures = 12;   // from one character to another
    private const int ThinkPictures = 8;     // into and out of looking thoughtful
    private const int SettlePictures = 8;    // out of talking: nothing is waiting for it, so unhurried
    private const int AheadPictures = 4;     // her mouth starts to open this long before her voice (AudioEngine.LeadIn makes room for it)
    private const int QuietPictures = 10;    // a pause this long ends the talking (0.4 s at 24 fps)
    private const int ClosePictures = 3;     // and her mouth begins to close this far into it
    private const double SamePose = 1.8;     // preview difference at which an expression can start at once

    private readonly int displayWidth, displayHeight;
    private volatile CharacterSet set;           // the character playing
    private volatile CharacterSet? coming;       // the one to change to
    private readonly Screen screen;
    private readonly VoiceTimeline voice;
    private readonly Thread thread;
    private readonly Random random = new();
    private volatile bool running = true;
    private volatile string? wanted;
    private long thinkUntil;                 // the playback position at which a filler ends

    /// <summary>The playback position (48 kHz frames) being heard now</summary>
    public Func<long>? Position { get; set; }

    private FacePlayer(string folder, VoiceTimeline voice, DisplayController display) {
        this.voice = voice;
        display.Enable();   // stays on when the program ends
        (this.displayWidth, this.displayHeight) = (display.Width, display.Height);
        this.set = CharacterSet.Load(folder, this.displayWidth, this.displayHeight);
        this.screen = new Screen(display);

        this.thread = new Thread(this.Run) { IsBackground = true, Name = "face" };
        this.thread.Start();
    }

    /// <summary>Starts her face on the display; null (and the reason in the log) if it cannot: the chatbot then runs without it</summary>
    public static FacePlayer? TryStart(string folder, VoiceTimeline voice, DisplayController display) {
        try {
            var face = new FacePlayer(folder, voice, display);
            Log.Write($"Face: {face.set.Info.Name} from {folder}, {face.set.Clips.Count} clips, {face.set.Info.Fps} pictures/s");
            return face;
        }
        catch (Exception e) {
            Log.Write($"No face: {e.Message}");
            return null;
        }
    }

    /// <summary>Shows another character, blending into it (on failure the current one stays)</summary>
    public void Switch(string folder) {
        try {
            var next = CharacterSet.Load(folder, this.displayWidth, this.displayHeight);
            this.wanted = null;
            Interlocked.Exchange(ref this.coming, next)?.Dispose();    // one never shown
            Log.Write($"Face: changing to {next.Info.Name}");
        }
        catch (Exception e) {
            Log.Write($"Cannot show the character in {folder}: {e.Message}");
        }
    }

    /// <summary>
    /// What is heard up to this playback position is a filler ("let me think"):
    /// she looks thoughtful instead of talking
    /// </summary>
    public void Think(long untilPosition) => Interlocked.Exchange(ref this.thinkUntil, untilPosition);

    /// <summary>Plays a clip once, as soon as the one playing allows ("smile", "thinking", ...)</summary>
    public void Play(string clip) {
        if ((this.coming ?? this.set).Clips.ContainsKey(clip)) {
            this.wanted = clip;
        }
    }

    // Mostly the calm second idle clip; now and then the first, never twice in a row
    private string NextIdle(string last) {
        if (!this.set.Clips.ContainsKey("idle2")) {
            return "idle";
        }
        return last != "idle" && this.random.NextDouble() < 0.3 ? "idle" : "idle2";
    }

    // The picture of another clip, between from and to, that looks most like a
    // clip's picture, and how different they are; -1 without previews
    private int Closest(string clip, int picture, string other, int from, int to, out double difference) {
        difference = double.MaxValue;
        if (!this.set.Previews.TryGetValue(clip, out var now) || !this.set.Previews.TryGetValue(other, out var there)) {
            return -1;
        }
        var best = -1;
        for (var i = from; i <= to; i++) {
            if (now.Difference(picture, there, i) is var d && d < difference) {
                (best, difference) = (i, d);
            }
        }
        return best;
    }

    // Where in "talk" to start when her voice is heard so many pictures from
    // now, and in which direction: her mouth is open by then, and the first
    // picture is the one most like the picture on the screen. The clip's own
    // beginning, where she opens her mouth, counts too.
    private (int Picture, int Step) StartTalking(string clip, int picture, int ahead) {
        var set = this.set;
        (int, int) best = (Math.Min(set.TalkFrom + 4, set.TalkTo), 1);
        if (set.MouthOpen is not { } open || !set.Previews.TryGetValue(clip, out var now) || !set.Previews.TryGetValue("talk", out var talk)) {
            return best;
        }
        var least = double.MaxValue;
        for (var i = 0; i <= set.TalkTo; i++) {
            var forward = i + ahead <= set.TalkTo && open[i + ahead];
            var backward = i - ahead >= set.TalkFrom && open[i - ahead];
            if ((forward || backward) && now.Difference(picture, talk, i) is var d && d < least) {
                (best, least) = ((i, forward ? 1 : -1), d);
            }
        }
        return best;
    }

    // Where to go on after talking: the picture most like the last one of
    // "talk", in an idle clip or in the closed-mouth end of "talk" itself
    private (string Clip, int Picture)? Settle(int talkPicture) {
        (string, int)? best = null;
        var least = double.MaxValue;
        foreach (var (name, from) in new[] { ("idle2", 0), ("idle", 0), ("talk", this.set.TalkTo + 3) }) {
            if (!this.set.Clips.TryGetValue(name, out var clip)) {
                continue;
            }
            if (this.Closest("talk", talkPicture, name, from, clip.Count - 1, out var difference) is var picture && picture >= 0 &&
                difference < least) {
                (best, least) = ((name, picture), difference);
            }
        }
        return best;
    }

    private void Run() {
        try {
            // Decode at the character's own size, not the display's: the
            // character may be smaller than the screen and we blit it into
            // the center of the (already black) framebuffer.
            var charWidth = this.set.Info.Width;
            var charHeight = this.set.Info.Height;
            // Each JPEG picture is decoded straight into an RGB565 canvas
            // (libendpoint's libjpeg-turbo), the format the screen is flushed in
            using var pictureCanvas = Canvas.Create(charWidth, charHeight, PixelFormat.Rgb565);
            using var previousCanvas = Canvas.Create(charWidth, charHeight, PixelFormat.Rgb565);
            var (picture, previous) = (pictureCanvas, previousCanvas);   // previous: the picture on the screen
            var current = this.NextIdle("");
            var index = 0;

            // the talking video: its part with speech, played back and forth
            var talkAt = this.set.TalkFrom;
            var talkStep = 1;
            var talking = false;
            var quiet = 0;
            var blend = 0;       // pictures left in a blend

            var clock = Stopwatch.StartNew();
            long shown = 0;
            var report = Stopwatch.StartNew();
            int pictures = 0, late = 0;
            double busy = 0, sending = 0;
            var processor = Environment.CpuUsage.TotalTime;

            while (this.running) {
                if (Interlocked.Exchange(ref this.coming, null) is { } next0) {
                    if (next0.Info.Width != charWidth || next0.Info.Height != charHeight) {
                        Log.Write($"Cannot switch to {next0.Info.Name}: {next0.Info.Width}x{next0.Info.Height} vs current {charWidth}x{charHeight}");
                        next0.Dispose();
                    } else {
                        var old = this.set;
                        this.set = next0;
                        old.Dispose();
                        (current, index) = (this.NextIdle(""), 0);
                        (talking, talkAt, talkStep, quiet, blend) = (false, next0.TalkFrom, 1, 0, SwitchPictures);
                        clock.Restart();
                        shown = 0;
                        // A filler/thinking signal belonged to the previous persona:
                        // if it stays set, the new persona's mouth is locked shut
                        // in "thinking" pose while they are actually speaking.
                        Interlocked.Exchange(ref this.thinkUntil, 0);
                    }
                }
                var set = this.set;
                var talk = set.Talk;
                var perPicture = 1000.0 / set.Info.Fps;
                var positionsPerPicture = 48000 / set.Info.Fps;
                var wait = shown * perPicture - clock.Elapsed.TotalMilliseconds;
                if (wait > 1) {
                    Thread.Sleep((int)wait);
                } else if (wait < -500) {
                    clock.Restart();     // far behind (the program was busy): carry on from here
                    shown = 0;
                }
                if (-wait > perPicture) {
                    late++;
                }

                var started = Stopwatch.GetTimestamp();
                var at = this.Position is { } position ? position() + Lead : -1;
                var heard = at >= 0 ? this.voice.At(at, positionsPerPicture) : Voice.Silent;
                // a filler is not talked, but the answer after it is
                var answer = set.Clips.ContainsKey("thinking") ? Math.Max(at, Interlocked.Read(ref this.thinkUntil)) : at;
                var soon = at >= 0 ? this.voice.NextSpeech(answer, at + AheadPictures * positionsPerPicture) : -1;
                var thinking = at >= 0 && at < answer && soon < 0;
                if (thinking && (talking || current != "thinking")) {
                    // from near its start, where it looks most like the picture on the screen
                    var near = this.Closest(talking ? "talk" : current, talking ? talkAt : Math.Max(0, index - 1),
                                            "thinking", 0, set.Clips["thinking"].Count / 10, out _);
                    (talking, current, index) = (false, "thinking", Math.Max(0, near));
                    blend = ThinkPictures;
                    this.wanted = null;
                }
                if (talk is not null && !thinking) {
                    var speaking = soon >= 0 || heard == Voice.Speaking;
                    quiet = speaking ? 0 : quiet + 1;
                    if (!talking && speaking) {
                        var ahead = soon > at ? (int)((soon - at) / positionsPerPicture) : 0;
                        (talkAt, talkStep) = this.StartTalking(current, Math.Min(index, set.Clips[current].Count - 1), ahead);
                        (talking, blend) = (true, Math.Clamp(ahead + 1, 2, BlendPictures));
                        if (this.wanted != "smile") {
                            this.wanted = null;        // too late for it; a smile can follow
                        }
                    } else if (talking && quiet >= ClosePictures &&
                               this.voice.NextSpeech(at, at + (QuietPictures - ClosePictures) * positionsPerPicture) < 0) {
                        (talking, blend) = (false, SettlePictures);
                        (current, index) = this.Settle(talkAt) ?? (this.NextIdle(current), 0);
                    }
                }

                var frames = talking ? talk! : set.Clips[current];
                picture.DrawImage(frames[talking ? talkAt : index], 0, 0);
                if (blend > 0) {
                    // an equal step from the picture on the screen towards the new one
                    Blend(picture.Buffer, previous.Buffer, 32 / blend);     // the last step is all of the new picture
                    blend--;
                }
                busy += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                started = Stopwatch.GetTimestamp();
                this.screen.Show(picture.Buffer, charWidth, charHeight);
                sending += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                (picture, previous) = (previous, picture);
                shown++;
                pictures++;

                if (talking) {
                    // (it may have started before TalkFrom, and is then on its way there)
                    if (talkStep > 0 ? talkAt >= set.TalkTo : talkAt <= set.TalkFrom) {
                        talkStep = -talkStep;
                    }
                    talkAt = Math.Clamp(talkAt + talkStep, 0, set.TalkTo);
                } else {
                    index++;
                    // An expression waiting starts when this clip ends, or as soon as
                    // an idle clip shows her in the pose the expression starts from
                    var next = this.wanted;
                    var now = index < frames.Count && next is not null && current.StartsWith("idle", StringComparison.Ordinal) &&
                              set.Previews.TryGetValue(current, out var here) && set.Previews.TryGetValue(next, out var there) &&
                              here.Difference(index, there, 0) <= SamePose;
                    if (now || index >= frames.Count) {
                        this.wanted = null;
                        current = next is not null && set.Clips.ContainsKey(next) ? next : this.NextIdle(current);
                        index = 0;
                        if (now) {
                            blend = BlendPictures;
                        }
                    }
                }

                if (report.Elapsed.TotalSeconds >= 30) {
                    using var process = Process.GetCurrentProcess();
                    var total = Environment.CpuUsage.TotalTime;
                    Log.Write($"(face: {pictures / report.Elapsed.TotalSeconds:F1} pictures/s, {late} late, " +
                              $"{busy / pictures:F1} ms each and {sending / pictures:F1} ms to send; the whole program uses {process.WorkingSet64 / 1048576} MB and " +
                              $"{(total - processor).TotalSeconds / report.Elapsed.TotalSeconds * 100:F0}% of one core)");
                    processor = total;
                    report.Restart();
                    pictures = late = 0;
                    busy = sending = 0;
                }
            }
        }
        catch (Exception e) {
            Log.Write($"Face stopped: {e.GetType().Name}: {e.Message}");
        }
    }

    // Mixes two RGB565 pictures into the first: weight 32 keeps it, 0 gives the
    // other. Red, green and blue are spread over 32 bits and mixed at once.
    private static void Blend(byte[] picture, byte[] other, int weight) {
        const uint Spread = 0x07E0F81F;
        var a = MemoryMarshal.Cast<byte, ushort>(picture.AsSpan());
        var b = MemoryMarshal.Cast<byte, ushort>(other.AsSpan(0, picture.Length));
        var w = (uint)weight;
        for (var i = 0; i < a.Length; i++) {
            uint x = a[i], y = b[i];
            x = (x | x << 16) & Spread;
            y = (y | y << 16) & Spread;
            var mixed = ((x * w + y * (32 - w)) >> 5) & Spread;
            a[i] = (ushort)(mixed | mixed >> 16);
        }
    }

    public void Dispose() {
        this.running = false;
        this.thread.Join(1000);
    }
}
