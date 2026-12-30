// The audio side: the ES7210 + ES8311 audio board on SAI2 at 48 kHz stereo (slot 0 = microphone, slot 1 = the
// speaker signal looped back by the codec board, the echo reference), the
// ES8311 / ES7210 codecs over I2C, and conversion to and from the 24 kHz mono
// 16-bit PCM that OpenAI Realtime uses. Echo cancelling and noise suppression
// run in SpeexDSP (C).

using System.Device.Gpio;
using GHIElectronics.Endpoint.Core;
using GHIElectronics.Endpoint.Devices.Sai;
using GHIElectronics.Endpoint.Drivers.Everest.ES7210;
using GHIElectronics.Endpoint.Drivers.Everest.ES8311;
using GHIElectronics.Endpoint.Pins;

namespace Chatbot;

internal sealed class AudioEngine : IDisposable {
    public const int WireRate = 48000;     // SAI2
    public const int AgentRate = 24000;    // OpenAI Realtime PCM
    public const int FrameSamples = AgentRate / 50; // 20 ms at 24 kHz

    private const string Sai = EPDomino24.Sai.I2s2;      // PE0 MCLK, PD13 BCLK, PD12 WS, PD11 out, PF11 in
    private const int I2cBus = EPDomino24.I2c.I2c4;     // PB6 SCL, PF15 SDA (mikroBUS #2)
    private const int PaPin = EPDomino24.Gpio.Pin.PC3;  // amplifier enable

    private readonly Settings settings;
    private readonly GpioController gpio;
    private readonly SaiPlayback playback;
    private readonly SaiRecording recording;
    private readonly ES8311Controller dac;
    private readonly ES7210Controller adc;
    private readonly Resampler micDown = new(1, WireRate, AgentRate);
    private readonly Resampler referenceDown = new(1, WireRate, AgentRate);
    private readonly Resampler speakerUp = new(1, AgentRate, WireRate);
    private readonly EchoCanceller? echo;
    private readonly Thread recorder;
    private volatile bool running = true;

    /// <summary>A 20 ms microphone frame, 24 kHz mono, echo removed (raised on the recording thread)</summary>
    public event Action<short[]>? MicFrame;

    public AudioEngine(Settings settings, GpioController gpio) {
        this.settings = settings;
        this.gpio = gpio;

        SaiController.Initialize(Sai);
        // The answer arrives faster than it is spoken: room for a long one, so that
        // queuing never holds up the messages that say the user is interrupting
        this.playback = new SaiPlayback(Sai, WireRate, 2, queueLength: TimeSpan.FromSeconds(30));
        this.recording = new SaiRecording(Sai, WireRate, 2);
        this.playback.Start();               // the clocks run from here
        this.recording.Start();

        I2cController.Initialize(I2cBus);
        this.dac = new ES8311Controller(I2cBus, gpio: gpio, paPin: PaPin);
        this.adc = new ES7210Controller(I2cBus);
        this.dac.Configure(WireRate);
        this.adc.Configure(WireRate);        // 4 inputs, TDM: slot 0 mic, slot 1 reference
        this.adc.SetGainDb(settings.MicGainDb);
        this.dac.Enable(true);
        this.adc.Enable(true);
        this.dac.Volume = settings.Volume;

        if (settings.EchoCancellation) {
            // 200 ms echo tail: the speaker is close and the box is small
            this.echo = new EchoCanceller(FrameSamples, AgentRate / 5, AgentRate);
        }

        this.recorder = new Thread(this.Record) { IsBackground = true, Name = "mic", Priority = ThreadPriority.AboveNormal };
        this.recorder.Start();
    }

    /// <summary>Told everything she is about to say, so her face knows when she is speaking</summary>
    public VoiceTimeline? Timeline { get; set; }

    /// <summary>Output volume 0 to 100</summary>
    public int Volume {
        get => this.dac.Volume;
        set => this.dac.Volume = Math.Clamp(value, 0, 100);
    }

    /// <summary>The playback frame (48 kHz) being heard now</summary>
    public long Position => this.playback.Position;

    /// <summary>Speech queued and not heard yet</summary>
    public TimeSpan Pending => this.playback.Pending;

    /// <summary>
    /// Queues speech: 24 kHz mono 16-bit little-endian PCM.
    /// Returns the playback frame (48 kHz) at which it starts to be heard.
    /// </summary>
    public long Play(ReadOnlySpan<byte> pcm24k) {
        // A filler (timer thread) and her answer (network thread) may come at once
        lock (this.speakerUp) {
            return this.PlayLocked(pcm24k);
        }
    }

    // A short silence before she starts to speak (0.2 s), so that her face has
    // the time to open her mouth: the first sound is played as soon as it comes
    private const int LeadIn = WireRate / 5;

    private long PlayLocked(ReadOnlySpan<byte> pcm24k) {
        var mono = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm24k).ToArray();
        if (this.settings.VoiceGainDb != 0) {
            Amplify(mono, Math.Pow(10, this.settings.VoiceGainDb / 20));
        }
        var up = new short[this.speakerUp.MaxOutput(mono.Length)];
        var n = this.speakerUp.Process(mono, up);
        var stereo = new short[n * 2];
        for (var i = 0; i < n; i++) {
            stereo[2 * i] = stereo[2 * i + 1] = up[i]; // the codec loops the right channel back as the reference
        }
        if (this.Timeline is not null && this.playback.Pending == TimeSpan.Zero) {
            this.playback.Write(new short[LeadIn * 2]);    // she starts to speak: her mouth opens first
        }
        var at = this.playback.Write(stereo);
        this.Timeline?.Add(at, mono);
        return at;
    }

    // Some voices are much quieter than others. Louder, with the highest peaks
    // rounded off smoothly instead of clipped.
    private static void Amplify(short[] samples, double gain) {
        const double Knee = 0.7;
        for (var i = 0; i < samples.Length; i++) {
            var v = samples[i] / 32768.0 * gain;
            var size = Math.Abs(v);
            if (size > Knee) {
                v = Math.Sign(v) * (Knee + (1 - Knee) * Math.Tanh((size - Knee) / (1 - Knee)));
            }
            samples[i] = (short)(v * 32767);
        }
    }

    /// <summary>Stops speaking at once (what is queued is dropped)</summary>
    public void StopSpeaking() {
        this.playback.Clear();               // frees a Play waiting for room
        lock (this.speakerUp) {
            this.playback.Clear();           // and drops what that one still added
            this.Timeline?.Cut(this.playback.EndPosition);
        }
    }

    private void Record() {
        var wire = new short[WireRate / 50 * 2];          // 20 ms, stereo
        var mic48 = new short[WireRate / 50];
        var reference48 = new short[WireRate / 50];
        var mic24 = new short[this.micDown.MaxOutput(mic48.Length)];
        var reference24 = new short[mic24.Length];
        var micQueue = new List<short>(FrameSamples * 4);
        var referenceQueue = new List<short>(FrameSamples * 4);
        var frameMic = new short[FrameSamples];
        var frameReference = new short[FrameSamples];

        while (this.running) {
            try {
                this.recording.Read(wire);
            }
            catch (Exception e) when (!this.running || e is TimeoutException) {
                if (this.running) {
                    Log.Write($"mic: {e.Message}");
                }
                continue;
            }
            for (var i = 0; i < mic48.Length; i++) {
                mic48[i] = wire[2 * i];
                reference48[i] = wire[2 * i + 1];
            }
            var m = this.micDown.Process(mic48, mic24);
            var r = this.referenceDown.Process(reference48, reference24);
            for (var i = 0; i < m; i++) {
                micQueue.Add(mic24[i]);
            }
            for (var i = 0; i < r; i++) {
                referenceQueue.Add(reference24[i]);
            }

            while (micQueue.Count >= FrameSamples && referenceQueue.Count >= FrameSamples) {
                micQueue.CopyTo(0, frameMic, 0, FrameSamples);
                referenceQueue.CopyTo(0, frameReference, 0, FrameSamples);
                micQueue.RemoveRange(0, FrameSamples);
                referenceQueue.RemoveRange(0, FrameSamples);

                var output = new short[FrameSamples];
                if (this.echo is not null) {
                    this.echo.Process(frameMic, frameReference, output); // always: it keeps learning the echo
                }
                else {
                    frameMic.CopyTo(output, 0);
                }
                var outputDb = Db(output);
                var micDb = Db(frameMic);
                var referenceDb = Db(frameReference);

                // The canceller needs about a second of her speech to learn the
                // echo (measured: 3-6 dB removed at first, 33-39 dB after 1.3 s).
                // Until it removes 20 dB for half a second, she cannot be interrupted.
                if (!this.EchoLearned && this.echo is not null && referenceDb > -35) {
                    this.learnedFrames = micDb - outputDb > 20 ? this.learnedFrames + 1 : 0;
                    if (this.learnedFrames >= 25) {
                        this.EchoLearned = true;
                        Log.Write($"(echo cancelling ready: removes {micDb - outputDb:F0} dB)");
                    }
                }

                // While she speaks (and a moment after, for the room's echo tail),
                // only sound clearly louder than her remaining echo goes on: the
                // user talking over her. Her own echo is sent as silence.
                var now = Environment.TickCount64;
                if (this.playback.Pending > TimeSpan.Zero) {
                    // Her voice reaches the microphone about 0.4 s after it is played
                    // (measured): when the microphone is muted while she
                    // speaks, keep it muted until that tail is over too, or her last
                    // words come back as the user's turn
                    this.speakingUntil = now + (this.settings.MuteWhileSpeaking ? 800 : 300);
                }
                if (now < this.speakingUntil) {
                    // Talking over her: loud enough for 150 ms in a row. Her echo
                    // leaves only short bursts; a voice lasts.
                    var canInterrupt = !this.settings.MuteWhileSpeaking && (this.EchoLearned || this.echo is null);
                    this.loudFrames = canInterrupt && outputDb >= this.settings.BargeInLevelDb ? this.loudFrames + 1 : 0;
                    if (this.loudFrames >= 8) {
                        this.gateOpenUntil = now + 600;
                    }
                    if (now >= this.gateOpenUntil) {
                        Array.Clear(output);
                    }
                }
                this.MicFrame?.Invoke(output);
            }
        }
    }

    private long speakingUntil, gateOpenUntil;
    private int learnedFrames, loudFrames;

    /// <summary>The echo canceller has learned the echo: talking over her is allowed</summary>
    public bool EchoLearned { get; private set; }

    private static double Db(ReadOnlySpan<short> samples) {
        double sum = 0;
        foreach (var s in samples) {
            sum += (double)s * s;
        }
        var rms = Math.Sqrt(sum / Math.Max(1, samples.Length));
        return rms < 1 ? -96 : 20 * Math.Log10(rms / 32768);
    }

    public void Dispose() {
        this.running = false;
        this.recorder.Join(1000);
        try {
            this.dac.Enable(false);
            this.adc.Enable(false);
        }
        catch (IOException) {
        }
        this.recording.Dispose();
        this.playback.Dispose();
        this.dac.Dispose();
        this.adc.Dispose();
        this.echo?.Dispose();
        this.micDown.Dispose();
        this.referenceDown.Dispose();
        this.speakerUp.Dispose();
        SaiController.UnInitialize(Sai);
    }
}
