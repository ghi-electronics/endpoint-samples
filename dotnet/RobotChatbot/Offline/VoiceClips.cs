// What she says while the system cannot be reached: recordings shipped with the
// program (Voice/*.wav, 24 kHz mono 16-bit), so she can talk without a network.
// To use your own voice, replace the files. A clip is read when it is said,
// never kept in memory.

namespace Chatbot;

internal sealed class VoiceClips {
    /// <summary>"Please wait, I'm connecting to the system."</summary>
    public const string Wait = "wait";

    /// <summary>"I lost the connection to the system. Please wait while I connect again."</summary>
    public const string Lost = "lost";

    private readonly AudioEngine audio;

    public VoiceClips(AudioEngine audio) => this.audio = audio;

    /// <summary>Plays Voice/&lt;name&gt;.wav; waits until it has been heard when <paramref name="wait"/></summary>
    public async Task SayAsync(string name, CancellationToken stop, bool wait = true) {
        var file = Path.Combine(AppContext.BaseDirectory, "Voice", $"{name}.wav");
        try {
            this.audio.Play(Wav.Read24kMono(file));
        }
        catch (Exception e) when (e is IOException or InvalidDataException) {
            Log.Write($"{file}: {e.Message}");
            return;
        }
        Log.Write($"SAYS: ({name}.wav)");
        while (wait && this.audio.Pending > TimeSpan.Zero && !stop.IsCancellationRequested) {
            await Task.Delay(100, CancellationToken.None);
        }
    }
}
