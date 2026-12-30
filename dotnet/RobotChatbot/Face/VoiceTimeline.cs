// When can she be heard speaking? Her speech's loudness is noted every 20 ms
// as it is queued for playing, with the playback position at which it will be
// heard; the screen then asks about the position being heard.

namespace Chatbot;

internal enum Voice {
    Silent,      // she is not speaking
    Pause,       // a quiet moment within what she says
    Speaking,
}

internal sealed class VoiceTimeline {
    private const int Window = 480;           // 20 ms at 24 kHz
    private const int PositionsPerSample = 2; // playback runs at 48 kHz

    private readonly object gate = new();
    private readonly List<(long Start, double Power)> sounds = new();
    private long expected = -1;               // where the next audio starts if it follows on
    private long partStart;                   // the window being filled
    private double partPower;
    private int partCount;
    private double peak = -20;                // how loud her voice is lately, dBFS

    /// <summary>Speech (24 kHz mono) that will be heard from this playback position (48 kHz frames)</summary>
    public void Add(long position, ReadOnlySpan<short> samples) {
        lock (this.gate) {
            // (a resampler may give a few samples more or less: that still follows on)
            if (Math.Abs(position - this.expected) > 96) {
                this.Drop(position);
                this.partCount = 0;
                this.partPower = 0;
            }
            var start = position - this.partCount * PositionsPerSample;
            this.expected = position + (long)samples.Length * PositionsPerSample;
            if (this.partCount == 0) {
                this.partStart = start;
            }
            foreach (var sample in samples) {
                var v = sample / 32768.0;
                this.partPower += v * v;
                if (++this.partCount == Window) {
                    this.sounds.Add((this.partStart, this.partPower / Window));
                    this.partStart += Window * PositionsPerSample;
                    this.partCount = 0;
                    this.partPower = 0;
                }
            }
        }
    }

    /// <summary>Speaking was stopped: nothing from this position on will be heard</summary>
    public void Cut(long position) {
        lock (this.gate) {
            this.Drop(position);
            this.partCount = 0;
            this.partPower = 0;
            this.expected = -1;
        }
    }

    private void Drop(long from) => this.sounds.RemoveAll(s => s.Start >= from);

    /// <summary>What is heard from <paramref name="position"/> for <paramref name="length"/> positions</summary>
    public Voice At(long position, int length) {
        double power = 0;
        var count = 0;
        var recently = false;
        lock (this.gate) {
            this.sounds.RemoveAll(s => s.Start < position - 48000);
            foreach (var (start, p) in this.sounds) {
                if (start >= position + length) {
                    break;
                }
                var end = start + Window * PositionsPerSample;
                if (end > position) {
                    power += p;
                    count++;
                } else if (end > position - 48000 * 3 / 10) {
                    recently = true;     // a short gap between pieces of her answer
                }
            }
        }
        if (count == 0) {
            return recently ? Voice.Pause : Voice.Silent;
        }
        var level = Decibels(power / count);
        this.peak = Math.Max(level, Math.Max(-35, this.peak - 0.15)); // falls about 4 dB a second
        return this.IsSpeech(level) ? Voice.Speaking : Voice.Pause;
    }

    /// <summary>
    /// Where speech will next be heard, between two playback positions; -1 if
    /// none is queued there. Lets her mouth start before the sound does.
    /// </summary>
    public long NextSpeech(long from, long to) {
        lock (this.gate) {
            for (var i = 0; i < this.sounds.Count && this.sounds[i].Start < to; i++) {
                // two windows (40 ms) together: a click is not speech
                if (this.sounds[i].Start + Window * PositionsPerSample > from && i + 1 < this.sounds.Count &&
                    this.IsSpeech(Decibels((this.sounds[i].Power + this.sounds[i + 1].Power) / 2))) {
                    return Math.Max(from, this.sounds[i].Start);
                }
            }
            return -1;
        }
    }

    private static double Decibels(double power) => 10 * Math.Log10(power + 1e-12);

    private bool IsSpeech(double level) => level >= -50 && this.peak - level <= 26;
}
