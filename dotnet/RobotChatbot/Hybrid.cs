// Online when it can be, waiting when it cannot.
//
// Once the board has the network (it brings it up at boot, see Network.cs), this
// sets the clock and checks that the system answers; then it is online (OpenAI
// Realtime). Until then, and whenever the system is lost for 30 s, she waits
// (WaitingAgent): spoken to, she says "Please wait, I'm connecting to the
// system", while the connection is tried again every 5 s.
//
// "System" is what answers online, OpenAI today. It is never named to the
// user, so it can become another service without new recordings.

namespace Chatbot;

internal sealed class Hybrid {
    private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClockTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(30);

    private readonly Settings settings;
    private readonly AudioEngine audio;
    private readonly Cast cast;
    private readonly VoiceClips voice;
    private readonly WaitingAgent waiting;
    private Clock? clock;
    private Assistant? assistant;
    private Fillers? fillers;
    private volatile IVoiceAgent? current;
    private bool noNetworkReported;

    /// <summary>"connecting", "ready", "listening", "speaking", "offline": for the LED</summary>
    public event Action<string>? StateChanged;

    /// <summary>A filler is playing up to this playback position (online only)</summary>
    public event Action<long>? Thinking;

    /// <summary>The assistant is about to talk for real: leave the "please wait" face</summary>
    public event Action? Ready;

    public Hybrid(Settings settings, AudioEngine audio, Cast cast, VoiceClips voice) {
        this.settings = settings;
        this.audio = audio;
        this.cast = cast;
        this.voice = voice;
        this.waiting = new WaitingAgent(voice, audio);
        this.waiting.StateChanged += s => this.StateChanged?.Invoke(s);
    }

    /// <summary>The microphone goes to whichever side is listening</summary>
    public void PushMicFrame(short[] frame) => this.current?.PushMicFrame(frame);

    public async Task RunAsync(CancellationToken stop) {
        this.current = this.waiting;
        this.StateChanged?.Invoke("offline");
        while (!stop.IsCancellationRequested) {
            if (!await this.ConnectAsync(stop)) {
                await Task.Delay(RetryEvery, stop);
                continue;
            }
            await this.RunOnlineAsync(stop);
            this.current = this.waiting;
            this.StateChanged?.Invoke("offline");
            if (!stop.IsCancellationRequested) {
                await this.voice.SayAsync(VoiceClips.Lost, stop);
            }
        }
    }

    /// <summary>The network, the clock and the system: true when all work</summary>
    private async Task<bool> ConnectAsync(CancellationToken stop) {
        if (!Network.IsConnected) {
            Network.Renew();
            if (!this.noNetworkReported) {
                this.noNetworkReported = true;
                Log.Write("No network yet: waiting for Ethernet or WiFi (set up in /config/network.json, enable at boot)");
            }
            return false;
        }
        Log.Write($"Network: {Network.Describe()}");

        // HTTPS needs the right date, and the board starts in the year 2000
        if (this.clock is null) {
            this.clock = new Clock(this.settings.TimeZone);
            try {
                if (!await this.clock.SyncAsync(stop).WaitAsync(ClockTimeout, stop)) {
                    Log.Write(this.clock.IsSet ? "No time server answered: using the board's clock" : "The date is unknown");
                }
            }
            catch (TimeoutException) {
                Log.Write("No time server answered in time");
            }
            Log.Write($"Date: {this.clock.Now:dddd yyyy-MM-dd HH:mm} {this.clock.Zone}");
        }
        return await OpenAiAgent.IsReachableAsync(this.settings, stop);
    }

    /// <summary>Online until stopped, or until the system has been gone for <see cref="LostAfter"/></summary>
    private async Task RunOnlineAsync(CancellationToken stop) {
        this.fillers ??= await Fillers.LoadAsync(this.settings, stop);   // made once, in her voice
        this.assistant ??= new Assistant(new MemoryStore(this.settings.AssistantFolder), this.clock!, this.cast) {
            IgnoresNoise = this.settings.IgnoreNoise,
        };
        var agent = new OpenAiAgent(this.settings, this.audio, this.fillers, this.assistant);
        var lastUp = Environment.TickCount64;     // the first connection gets the same time
        var up = false;
        agent.StateChanged += s => {
            if (s is "ready" or "listening" or "speaking") {
                lastUp = Environment.TickCount64;
                up = true;
                this.Ready?.Invoke();
            } else if (s is "offline") {
                up = false;
            }
            this.StateChanged?.Invoke(s);
        };
        agent.Thinking += position => this.Thinking?.Invoke(position);

        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop);
        this.current = agent;
        var run = agent.RunAsync(session.Token);
        while (!run.IsCompleted) {
            await Task.WhenAny(run, Task.Delay(1000, CancellationToken.None));
            if (up) {
                lastUp = Environment.TickCount64;
            } else if (Environment.TickCount64 - lastUp > LostAfter.TotalMilliseconds && !session.IsCancellationRequested) {
                Log.Write($"System: lost for {LostAfter.TotalSeconds:F0} s, waiting for it");
                session.Cancel();
            }
        }
        try {
            await run;
        }
        catch (OperationCanceledException) {
        }
        this.current = null;
        this.audio.StopSpeaking();
    }
}
