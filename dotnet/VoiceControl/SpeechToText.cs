// Speech to text on the board, with no network: sherpa-onnx (Apache-2.0,
// k2-fsa) running a 3.3-million-parameter streaming Zipformer trained on
// 10,000 hours of English (GigaSpeech, Apache-2.0). It turns the microphone
// into words while the person talks, and notices when they stop.
//
// Models/speech holds the model already prepared for ONNX Runtime (".ort"),
// so the board loads it in seconds. See Models/LICENSES.md.
//
// It runs on both of the EPN128's cores and keeps one guess at a time (greedy
// search). Even so, on that chip the model is a little slower than the
// microphone: given every moment of sound, it would fall further behind the
// longer it listens. So it is given only the sound around speech: a quiet
// room costs almost nothing, and the model catches up between sentences.
// Words it gets nearly right are corrected afterwards (Commands.cs).

using SherpaOnnx;

namespace VoiceControl;

internal sealed class SpeechToText : IDisposable {
    /// <summary>The sample rate the model works at</summary>
    private const int ModelRate = 16000;

    // The sound gate. A frame is "loud" when its level is well above the
    // room's own noise, which the gate keeps learning from the quiet frames.
    private const double LoudOverNoise = 3.0;       // about 10 dB above the room
    private const double MinLoudLevel = 150;        // of 32768: never open on near-silence
    private const double FirstNoiseLevel = 100;     // until the room has been heard
    private static readonly TimeSpan SoundBefore = TimeSpan.FromSeconds(0.3);   // so the first word is not cut
    // Longer than the 0.6 s of quiet that ends a sentence (below), so the
    // model always hears a sentence end before the gate closes
    private static readonly TimeSpan QuietToClose = TimeSpan.FromSeconds(1.5);

    private readonly OnlineRecognizer recognizer;
    private OnlineStream stream;
    private readonly int inputRate;
    private float[] samples = [];

    private readonly Queue<short[]> before = new();  // the latest sound while the gate is closed
    private double noiseLevel = FirstNoiseLevel;
    private bool open;
    private int quietSamples;                         // since the last loud frame

    /// <param name="inputRate">
    /// The microphone's sample rate. 16 kHz, the model's own, takes the least
    /// work on the board; at any other rate sherpa-onnx converts it first.
    /// </param>
    public SpeechToText(string folder, int inputRate) {
        this.inputRate = inputRate;
        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = ModelRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Path.Combine(folder, "encoder.int8.ort");
        config.ModelConfig.Transducer.Decoder = Path.Combine(folder, "decoder.int8.ort");
        config.ModelConfig.Transducer.Joiner = Path.Combine(folder, "joiner.int8.ort");
        config.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
        config.ModelConfig.NumThreads = 2;
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        // The end of a sentence: 0.6 s quiet after speech; 2.4 s of nothing at
        // all starts again; a command is never longer than 10 s
        config.EnableEndpoint = 1;
        config.Rule1MinTrailingSilence = 2.4f;
        config.Rule2MinTrailingSilence = 0.6f;
        config.Rule3MinUtteranceLength = 10f;
        this.recognizer = new OnlineRecognizer(config);
        this.stream = this.recognizer.CreateStream();
    }

    /// <summary>
    /// Takes microphone samples (mono, at inputRate). Returns the sentence when the
    /// person has just finished one, else null. Words only, upper case.
    /// </summary>
    public string? Accept(ReadOnlySpan<short> frame) {
        var level = Level(frame);
        var loud = level > Math.Max(MinLoudLevel, this.noiseLevel * LoudOverNoise);
        if (!loud) {
            // Follows a quieter room at once, a louder one slowly
            this.noiseLevel = level < this.noiseLevel ? level : this.noiseLevel * 0.99 + level * 0.01;
        }

        if (!this.open) {
            if (!loud) {
                this.before.Enqueue(frame.ToArray());
                while (this.before.Count * frame.Length > SoundBefore.TotalSeconds * this.inputRate) {
                    this.before.Dequeue();
                }
                return null;
            }
            // Sound: the model hears it from a moment before
            this.open = true;
            this.quietSamples = 0;
            while (this.before.TryDequeue(out var earlier)) {
                this.Feed(earlier);
            }
        }

        this.quietSamples = loud ? 0 : this.quietSamples + frame.Length;
        this.Feed(frame);

        string? sentence = null;
        if (this.recognizer.IsEndpoint(this.stream)) {
            sentence = this.TakeSentence();
        }
        if (this.quietSamples > QuietToClose.TotalSeconds * this.inputRate) {
            // Quiet again: whatever was heard is the sentence
            sentence ??= this.TakeSentence();
            this.open = false;
        }
        return sentence;
    }

    /// <summary>Forgets what was heard so far (after the board spoke)</summary>
    public void Restart() {
        this.stream.Dispose();
        this.stream = this.recognizer.CreateStream();
        this.before.Clear();
        this.open = false;
    }

    public void Dispose() {
        this.stream.Dispose();
        this.recognizer.Dispose();
    }

    private void Feed(ReadOnlySpan<short> frame) {
        if (this.samples.Length != frame.Length) {
            this.samples = new float[frame.Length];
        }
        for (var i = 0; i < frame.Length; i++) {
            this.samples[i] = frame[i] / 32768f;
        }
        this.stream.AcceptWaveform(this.inputRate, this.samples);
        while (this.recognizer.IsReady(this.stream)) {
            this.recognizer.Decode(this.stream);
        }
    }

    // The words heard since the last sentence, then starts afresh
    private string? TakeSentence() {
        var text = this.recognizer.GetResult(this.stream).Text.Trim();
        this.recognizer.Reset(this.stream);
        return text.Length > 0 ? text : null;
    }

    // The frame's loudness: its RMS, in 16-bit sample units
    private static double Level(ReadOnlySpan<short> frame) {
        long sum = 0;
        foreach (var s in frame) {
            sum += s * s;
        }
        return Math.Sqrt((double)sum / frame.Length);
    }
}
