// While the system cannot be reached: when someone speaks to her, she says
// "Please wait, I'm connecting to the system" in her own recorded voice.
//
// No speech model runs on the board: a voice is sound clearly above the
// room's own level for a while (VoiceTime), short knocks and clicks are not.
// After she has said it she waits (Quiet) before saying it again, so people
// talking nearby do not hear it over and over.

namespace Chatbot;

internal sealed class WaitingAgent : IVoiceAgent {
    private static readonly TimeSpan VoiceTime = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(25);
    private const double AboveRoomDb = 12;    // a voice is this much louder than the room
    private const double SoftestVoiceDb = -50;
    private const int GapFrames = 8;          // pauses between words up to 160 ms keep it one voice

    private readonly VoiceClips voice;
    private readonly AudioEngine audio;
    private double roomDb = -60;
    private int voiceFrames, gapFrames;
    private long saidAt = long.MinValue / 2;

    public WaitingAgent(VoiceClips voice, AudioEngine audio) {
        this.voice = voice;
        this.audio = audio;
    }

    public event Action<string>? StateChanged;

    // Nothing to think about
    public event Action<long>? Thinking {
        add { }
        remove { }
    }

    /// <summary>Waits: Hybrid connects meanwhile, and ends it by cancelling</summary>
    public async Task RunAsync(CancellationToken stop) {
        this.StateChanged?.Invoke("offline");
        await Task.Delay(Timeout.Infinite, stop);
    }

    /// <summary>A 20 ms microphone frame (on the recording thread)</summary>
    public void PushMicFrame(short[] frame) {
        var db = Level(frame);
        if (this.audio.Pending > TimeSpan.Zero || db <= -96) {
            this.voiceFrames = this.gapFrames = 0;     // her own voice (the microphone is muted meanwhile)
            return;
        }
        if (db > Math.Max(this.roomDb + AboveRoomDb, SoftestVoiceDb)) {
            this.voiceFrames++;
            this.gapFrames = 0;
        } else {
            // The room's level follows quiet sound quickly and loud sound slowly
            this.roomDb = Math.Clamp(this.roomDb + (db < this.roomDb ? 0.2 : 0.01) * (db - this.roomDb), -70, -30);
            if (++this.gapFrames > GapFrames) {
                this.voiceFrames = 0;
            }
        }
        var now = Environment.TickCount64;
        if (this.voiceFrames * 20 >= VoiceTime.TotalMilliseconds && now - this.saidAt >= Quiet.TotalMilliseconds) {
            this.saidAt = now;
            this.voiceFrames = 0;
            _ = Task.Run(() => this.voice.SayAsync(VoiceClips.Wait, CancellationToken.None, wait: false));
        }
    }

    private static double Level(ReadOnlySpan<short> samples) {
        double sum = 0;
        foreach (var s in samples) {
            sum += (double)s * s;
        }
        var rms = Math.Sqrt(sum / Math.Max(1, samples.Length));
        return rms < 1 ? -96 : 20 * Math.Log10(rms / 32768);
    }
}
