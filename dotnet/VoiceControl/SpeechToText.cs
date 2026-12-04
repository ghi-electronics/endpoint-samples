// Speech to text on the board, with no network: sherpa-onnx (Apache-2.0,
// k2-fsa) running a 3.3-million-parameter streaming Zipformer trained on
// 10,000 hours of English (GigaSpeech, Apache-2.0). It turns the microphone
// into words while the person talks, and notices when they stop.
//
// Models/speech holds the model already prepared for ONNX Runtime (".ort"),
// so the board loads it in seconds. See Models/LICENSES.md.
//
// It runs on both of the EPN128's cores and keeps one guess at a time (greedy
// search): on this chip that is what keeps up with the microphone. Words it
// gets nearly right are corrected afterwards (Commands.cs).

using SherpaOnnx;

namespace VoiceControl;

internal sealed class SpeechToText : IDisposable {
    /// <summary>The sample rate the model works at</summary>
    private const int ModelRate = 16000;

    private readonly OnlineRecognizer recognizer;
    private OnlineStream stream;
    private readonly int inputRate;
    private float[] samples = [];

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
        if (!this.recognizer.IsEndpoint(this.stream)) {
            return null;
        }
        var text = this.recognizer.GetResult(this.stream).Text.Trim();
        this.recognizer.Reset(this.stream);
        return text.Length > 0 ? text : null;
    }

    /// <summary>Forgets what was heard so far (after the board spoke)</summary>
    public void Restart() {
        this.stream.Dispose();
        this.stream = this.recognizer.CreateStream();
    }

    public void Dispose() {
        this.stream.Dispose();
        this.recognizer.Dispose();
    }
}
