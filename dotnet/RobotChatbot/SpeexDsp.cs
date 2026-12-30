// SpeexDSP (libspeexdsp.so.1, in the firmware; BSD-3-Clause, Xiph.org):
// echo cancelling, noise suppression and sample-rate conversion, in C.

using System.Runtime.InteropServices;

namespace Chatbot;

internal static unsafe partial class SpeexDsp {
    private const string Library = "libspeexdsp.so.1";

    public const int EchoSetSamplingRate = 24;
    public const int PreprocessSetDenoise = 0;
    public const int PreprocessSetAgc = 2;
    public const int PreprocessSetAgcLevel = 6;
    public const int PreprocessSetNoiseSuppress = 18;
    public const int PreprocessSetEchoSuppress = 20;
    public const int PreprocessSetEchoSuppressActive = 22;
    public const int PreprocessSetEchoState = 24;

    [LibraryImport(Library, EntryPoint = "speex_echo_state_init")]
    public static partial nint EchoInit(int frameSize, int filterLength);

    [LibraryImport(Library, EntryPoint = "speex_echo_state_destroy")]
    public static partial void EchoDestroy(nint state);

    [LibraryImport(Library, EntryPoint = "speex_echo_cancellation")]
    public static partial void EchoCancel(nint state, short* recorded, short* played, short* output);

    [LibraryImport(Library, EntryPoint = "speex_echo_ctl")]
    public static partial int EchoCtl(nint state, int request, void* value);

    [LibraryImport(Library, EntryPoint = "speex_preprocess_state_init")]
    public static partial nint PreprocessInit(int frameSize, int sampleRate);

    [LibraryImport(Library, EntryPoint = "speex_preprocess_state_destroy")]
    public static partial void PreprocessDestroy(nint state);

    [LibraryImport(Library, EntryPoint = "speex_preprocess_run")]
    public static partial int PreprocessRun(nint state, short* samples);

    [LibraryImport(Library, EntryPoint = "speex_preprocess_ctl")]
    public static partial int PreprocessCtl(nint state, int request, void* value);

    [LibraryImport(Library, EntryPoint = "speex_resampler_init")]
    public static partial nint ResamplerInit(uint channels, uint inRate, uint outRate, int quality, out int error);

    [LibraryImport(Library, EntryPoint = "speex_resampler_destroy")]
    public static partial void ResamplerDestroy(nint state);

    [LibraryImport(Library, EntryPoint = "speex_resampler_process_interleaved_int")]
    public static partial int ResamplerProcess(nint state, short* input, ref uint inputFrames, short* output, ref uint outputFrames);
}

/// <summary>Sample-rate conversion (SpeexDSP's resampler), interleaved 16-bit</summary>
internal sealed unsafe class Resampler : IDisposable {
    private nint state;
    private readonly int channels;
    private readonly int inRate, outRate;

    public Resampler(int channels, int inRate, int outRate, int quality = 5) {
        this.channels = channels;
        this.inRate = inRate;
        this.outRate = outRate;
        this.state = SpeexDsp.ResamplerInit((uint)channels, (uint)inRate, (uint)outRate, quality, out var error);
        if (this.state == 0) {
            throw new InvalidOperationException($"SpeexDSP resampler: error {error}");
        }
    }

    /// <summary>Output samples for <paramref name="inputSamples"/> input samples (upper bound)</summary>
    public int MaxOutput(int inputSamples) => (int)((long)inputSamples * this.outRate / this.inRate) + 16 * this.channels;

    /// <summary>Converts all of <paramref name="input"/>; returns the samples written to <paramref name="output"/></summary>
    public int Process(ReadOnlySpan<short> input, Span<short> output) {
        uint inFrames = (uint)(input.Length / this.channels);
        uint outFrames = (uint)(output.Length / this.channels);
        fixed (short* i = input)
        fixed (short* o = output) {
            SpeexDsp.ResamplerProcess(this.state, i, ref inFrames, o, ref outFrames);
        }
        return (int)outFrames * this.channels;
    }

    public void Dispose() {
        if (this.state != 0) {
            SpeexDsp.ResamplerDestroy(this.state);
            this.state = 0;
        }
    }
}

/// <summary>
/// Echo cancelling plus noise suppression on one microphone, with the
/// speaker signal as reference. Frames of a fixed size.
/// </summary>
internal sealed unsafe class EchoCanceller : IDisposable {
    private nint echo, preprocess;

    public int FrameSize { get; }

    /// <param name="frameSize">samples per frame (10-20 ms)</param>
    /// <param name="filterLength">echo tail in samples (100-300 ms)</param>
    /// <param name="sampleRate">Hz</param>
    /// <param name="noiseSuppressDb">noise reduction, negative dB</param>
    public EchoCanceller(int frameSize, int filterLength, int sampleRate, int noiseSuppressDb = -25) {
        this.FrameSize = frameSize;
        this.echo = SpeexDsp.EchoInit(frameSize, filterLength);
        this.preprocess = SpeexDsp.PreprocessInit(frameSize, sampleRate);
        if (this.echo == 0 || this.preprocess == 0) {
            throw new InvalidOperationException("SpeexDSP: cannot start echo cancelling");
        }
        var rate = sampleRate;
        SpeexDsp.EchoCtl(this.echo, SpeexDsp.EchoSetSamplingRate, &rate);
        var echoState = this.echo;
        SpeexDsp.PreprocessCtl(this.preprocess, SpeexDsp.PreprocessSetEchoState, (void*)echoState);
        var on = 1;
        SpeexDsp.PreprocessCtl(this.preprocess, SpeexDsp.PreprocessSetDenoise, &on);
        var suppress = noiseSuppressDb;
        SpeexDsp.PreprocessCtl(this.preprocess, SpeexDsp.PreprocessSetNoiseSuppress, &suppress);
        // Residual echo: stronger than SpeexDSP's defaults (-40 / -15 dB), as the
        // speaker sits next to the microphones
        var echoSuppress = -60;
        SpeexDsp.PreprocessCtl(this.preprocess, SpeexDsp.PreprocessSetEchoSuppress, &echoSuppress);
        var echoSuppressActive = -45;
        SpeexDsp.PreprocessCtl(this.preprocess, SpeexDsp.PreprocessSetEchoSuppressActive, &echoSuppressActive);
    }

    /// <summary>Removes <paramref name="speaker"/>'s echo from <paramref name="mic"/> into <paramref name="output"/></summary>
    public void Process(ReadOnlySpan<short> mic, ReadOnlySpan<short> speaker, Span<short> output) {
        fixed (short* m = mic)
        fixed (short* s = speaker)
        fixed (short* o = output) {
            SpeexDsp.EchoCancel(this.echo, m, s, o);
            SpeexDsp.PreprocessRun(this.preprocess, o);
        }
    }

    public void Dispose() {
        if (this.preprocess != 0) {
            SpeexDsp.PreprocessDestroy(this.preprocess);
            this.preprocess = 0;
        }
        if (this.echo != 0) {
            SpeexDsp.EchoDestroy(this.echo);
            this.echo = 0;
        }
    }
}
