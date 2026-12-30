// The AI side, behind IVoiceAgent so another service can replace OpenAI
// without touching the audio or the app.
//
// OpenAI Realtime over a WebSocket (the official OpenAI NuGet package):
// microphone audio goes up as 24 kHz PCM, speech comes back as 24 kHz PCM.
// OpenAI's server voice detection decides when the user has finished; when
// the user starts talking over the answer, the answer stops at once and
// OpenAI is told how much of it was actually heard (truncate), so the
// conversation stays true.

#pragma warning disable OPENAI002 // OpenAI's Realtime API is marked "for evaluation"

using System.Threading.Channels;
using OpenAI.Realtime;

namespace Chatbot;

internal interface IVoiceAgent {
    /// <summary>Connects and talks until <paramref name="stop"/>; reconnects by itself</summary>
    Task RunAsync(CancellationToken stop);

    /// <summary>A 20 ms microphone frame (24 kHz mono)</summary>
    void PushMicFrame(short[] frame);

    /// <summary>"connecting", "ready" (connected, about to greet), "listening", "speaking", "offline"</summary>
    event Action<string>? StateChanged;

    /// <summary>A filler is playing, up to this playback position: look thoughtful</summary>
    event Action<long>? Thinking;
}

internal sealed class OpenAiAgent : IVoiceAgent {
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan GreetingDelay = TimeSpan.FromSeconds(1);   // after "ready" (the LED off)

    private readonly Settings settings;
    private readonly AudioEngine audio;
    private readonly Channel<short[]> mic = Channel.CreateBounded<short[]>(
        new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    // The answer being heard: its item, and where it starts in the playback (48 kHz frames)
    private string? speakingItem;
    private long speakingStart;
    private long speakingFrames;   // the answer's audio so far, in playback frames (48 kHz)
    private long inputTokens, outputTokens;
    private readonly DateTime started = DateTime.Now;

    public event Action<string>? StateChanged;
    public event Action<long>? Thinking;

    private readonly Fillers fillers;
    private int turn;                 // counts the user's turns (speech stopped)
    private volatile bool answering;  // her answer to this turn has started
    private readonly object speech = new();   // a filler never starts once her answer has
    private long sentMs;              // microphone audio sent this session, ms
    private long turnEnded;           // when OpenAI noticed the end of the user's turn (ticks)
    private volatile bool userSpeaking, responseActive;
    private readonly Assistant assistant;
    private DateOnly instructionsDay; // the day the session's instructions were written
    private CancellationTokenSource? sessionStop;  // triggered to force a reconnect (voice change)
    private string sessionVoice = "";              // the voice the current session was opened with
    private bool greeted;             // once: not again when only the connection was lost for a moment

    public OpenAiAgent(Settings settings, AudioEngine audio, Fillers fillers, Assistant assistant) {
        this.settings = settings;
        this.audio = audio;
        this.fillers = fillers;
        this.assistant = assistant;
    }

    // The user stopped talking: if her answer has not started after a moment,
    // she says a filler. Her answer follows it.
    private void StartFillerTimer() {
        if (this.settings.FillerDelayMs <= 0) {
            return;
        }
        var myTurn = Interlocked.Increment(ref this.turn);
        this.answering = false;
        _ = Task.Delay(this.settings.FillerDelayMs).ContinueWith(_ => {
            lock (this.speech) {
                if (myTurn == Volatile.Read(ref this.turn) && !this.answering && this.fillers.Pick() is { } clip) {
                    Log.Write("(filler)");
                    var at = this.audio.Play(clip);
                    // 24 kHz 16-bit audio: its bytes are as many 48 kHz playback positions
                    this.Thinking?.Invoke(at + clip.Length);
                }
            }
        }, TaskScheduler.Default);
    }

    private void PlayAnswer(string itemId, byte[] pcm) {
        if (this.turnEnded != 0) {
            Log.Write($"(her voice {(Environment.TickCount64 - this.turnEnded) / 1000.0:F1} s after that)");
            this.turnEnded = 0;
        }
        long at;
        lock (this.speech) {
            this.answering = true;
            at = this.audio.Play(pcm);
        }
        if (itemId != this.speakingItem) {
            this.speakingItem = itemId;
            this.speakingStart = at;
            this.speakingFrames = 0;
            this.StateChanged?.Invoke("speaking");
        }
        this.speakingFrames += (long)pcm.Length / 2 * AudioEngine.WireRate / AudioEngine.AgentRate;
    }

    public void PushMicFrame(short[] frame) => this.mic.Writer.TryWrite(frame);

    /// <summary>
    /// Whether the system (OpenAI) answers with this key, within 10 s. Needs the
    /// right date on the board (HTTPS checks it), so the clock is set first.
    /// </summary>
    public static async Task<bool> IsReachableAsync(Settings settings, CancellationToken stop) {
        if (string.IsNullOrWhiteSpace(settings.ApiKey)) {
            Log.Write($"System: no OpenAI API key: put it in {Settings.KeyPath} (on the SD card, with a PC)");
            return false;
        }
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", settings.ApiKey);
            using var response = await http.SendAsync(request, stop);
            if (response.IsSuccessStatusCode) {
                return true;
            }
            var unauthorized = response.StatusCode == System.Net.HttpStatusCode.Unauthorized;
            Log.Write($"System: OpenAI answered {(int)response.StatusCode} {response.ReasonPhrase}{(unauthorized ? " (the API key is wrong or expired)" : "")}");
        }
        catch (Exception e) when ((e is HttpRequestException or TaskCanceledException) && !stop.IsCancellationRequested) {
            Log.Write($"System: {e.Message}");
        }
        return false;
    }

    public async Task RunAsync(CancellationToken stop) {
        var delay = TimeSpan.FromSeconds(2);
        while (!stop.IsCancellationRequested) {
            try {
                while (!Network.IsConnected) {
                    Network.Renew();
                    await Task.Delay(1000, stop);
                }
                await this.SessionAsync(stop);
                delay = TimeSpan.FromSeconds(2);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) {
                break;
            }
            catch (Exception e) {
                Log.Write($"OpenAI: {e.GetType().Name}: {e.Message}");
            }
            this.StateChanged?.Invoke("offline");
            this.audio.StopSpeaking();
            Log.Write($"Reconnecting in {delay.TotalSeconds:F0} s");
            await Task.Delay(delay, stop).ConfigureAwait(false);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    private async Task SessionAsync(CancellationToken stop) {
        this.StateChanged?.Invoke("connecting");
        this.sessionVoice = this.assistant.ActiveVoice;
        var client = new RealtimeClient(this.settings.ApiKey);
        using var session = await client.StartConversationSessionAsync(this.settings.Model, cancellationToken: stop);
        await session.ConfigureConversationSessionAsync(this.SessionOptions(), stop);
        Log.Write($"OpenAI: connected ({this.settings.Model}, voice {this.sessionVoice})");

        Interlocked.Exchange(ref this.sentMs, 0);   // OpenAI's audio times start again with each session
        this.userSpeaking = this.responseActive = false;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Interlocked.Exchange(ref this.sessionStop, cts);
        var sessionStop = cts;   // keep the local name for the rest of the method
        var sender = Task.Run(() => this.SendMicAsync(session, sessionStop.Token), sessionStop.Token);

        // Ready: the LED goes off, and a second later she greets the user
        this.StateChanged?.Invoke("ready");
        if (!this.greeted) {
            await Task.Delay(GreetingDelay, stop);
            await session.AddItemAsync(RealtimeItem.CreateSystemMessageItem(
                "Greet the user now, with the greeting in your rules."), stop);     // Prompts/default_rule.md
            await session.StartResponseAsync(stop);
            this.greeted = true;
        }

        var watcher = Task.Run(() => this.WatchClockAsync(session, sessionStop.Token), sessionStop.Token);

        try {
            // sessionStop (not stop) so a voice-change reconnect from RunToolsAsync
            // actually breaks this loop: cancelling sessionStop ends the session.
            await foreach (var update in session.ReceiveUpdatesAsync(sessionStop.Token)) {
                await this.HandleAsync(session, update, sessionStop.Token);
            }
        }
        catch (OperationCanceledException) when (sessionStop.IsCancellationRequested && !stop.IsCancellationRequested) {
            // Deliberate reconnect (voice change). The outer RunAsync loop reopens the session.
        }
        finally {
            sessionStop.Cancel();
            Interlocked.CompareExchange(ref this.sessionStop, null, cts);
            try {
                await Task.WhenAll(sender, watcher);
            }
            catch (OperationCanceledException) {
            }
        }
    }

    // Reminders when a task's time comes, and new instructions when the day changes
    private async Task WatchClockAsync(RealtimeSessionClient session, CancellationToken stop) {
        using var every = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await every.WaitForNextTickAsync(stop)) {
            try {
                if (!Network.IsConnected) {
                    this.Reconnect("the network is gone");
                    return;
                }
                if (this.assistant.Today != this.instructionsDay) {
                    this.instructionsDay = this.assistant.Today;
                    await session.ConfigureConversationSessionAsync(
                        new RealtimeConversationSessionOptions { Instructions = this.assistant.Instructions(this.BasicInstructions) }, stop);
                }
                // only in a quiet moment: nobody is talking
                if (!this.settings.Reminders || this.userSpeaking || this.responseActive || this.audio.Pending > TimeSpan.Zero) {
                    continue;
                }
                var due = this.assistant.DueReminders();
                if (due.Count == 0) {
                    continue;
                }
                var tasks = string.Join("; ", due);
                Log.Write($"(reminder: {tasks})");
                await session.AddItemAsync(RealtimeItem.CreateSystemMessageItem(
                    $"It is time for this on today's schedule: {tasks}. Remind the user now in one friendly sentence, " +
                    "in the language you have been speaking."), stop);
                await session.StartResponseAsync(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException) {
                Log.Write($"Reminder: {e.Message}");
            }
        }
    }

    // Runs the functions she asked for, then lets her answer with the results.
    // Not on the receive loop: reading a web page takes seconds, and the user
    // must be able to talk meanwhile.
    private async Task RunToolsAsync(RealtimeSessionClient session, List<RealtimeFunctionCallItem> calls, CancellationToken stop) {
        try {
            // She heard noise, not someone talking to her: stay silent
            if (calls.All(c => c.FunctionName == Assistant.IgnoreNoise)) {
                Log.Write("(noise ignored, no answer)");
                foreach (var call in calls) {
                    await session.AddItemAsync(RealtimeItem.CreateFunctionCallOutputItem(call.CallId, "Ignored. Say nothing."), stop);
                }
                return;
            }
            calls = calls.Where(c => c.FunctionName != Assistant.IgnoreNoise).ToList();
            foreach (var call in calls) {
                var arguments = call.FunctionArguments?.ToString() ?? "";
                Log.Write($"(function {call.FunctionName} {arguments})");
                if (call.FunctionName == "switch_assistant") {
                    // the goodbye is heard on the old face first
                    for (var i = 0; i < 100 && this.audio.Pending > TimeSpan.Zero && !this.userSpeaking; i++) {
                        await Task.Delay(50, stop);
                    }
                }
                var result = await this.assistant.RunAsync(call.FunctionName, arguments, stop);
                var voiceChanged = false;
                if (call.FunctionName == "switch_assistant") {
                    voiceChanged = this.assistant.ActiveVoice != this.sessionVoice;
                    if (!voiceChanged) {
                        await session.ConfigureConversationSessionAsync(
                            new RealtimeConversationSessionOptions { Instructions = this.assistant.Instructions(this.BasicInstructions) }, stop);
                    }
                }
                Log.Write($"(result: {(result.Length > 200 ? result[..200] + "..." : result).ReplaceLineEndings(" | ")})");
                await session.AddItemAsync(RealtimeItem.CreateFunctionCallOutputItem(call.CallId, result), stop);
                if (voiceChanged) {
                    // The new person speaks with a different voice: reconnect with that voice.
                    // The outer RunAsync loop reopens the session; its greeting is said by the new persona.
                    Log.Write($"(reconnecting to switch voice: {this.sessionVoice} -> {this.assistant.ActiveVoice})");
                    this.greeted = false;
                    this.sessionStop?.Cancel();
                    return;
                }
            }
            // If the user is talking, her answer to them will include the results
            if (!this.userSpeaking && !this.responseActive) {
                await session.StartResponseAsync(stop);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) {
            Log.Write($"Function call: {e.Message}");
        }
    }

    private string BasicInstructions => $"{this.settings.Instructions} {this.settings.VoiceStyle}";

    private RealtimeConversationSessionOptions SessionOptions() {
        this.instructionsDay = this.assistant.Today;
        var options = new RealtimeConversationSessionOptions {
            Instructions = this.assistant.Instructions(this.BasicInstructions),
            AudioOptions = new RealtimeConversationSessionAudioOptions {
                InputAudioOptions = new RealtimeConversationSessionInputAudioOptions {
                    AudioFormat = new RealtimePcmAudioFormat(),     // 24 kHz, 16-bit, mono
                    // No language given: it follows the user
                    AudioTranscriptionOptions = new RealtimeAudioTranscriptionOptions { Model = this.settings.TranscriptionModel },
                    // Server voice detection: the user's turn ends after a
                    // fixed silence, so she answers quickly. (Semantic detection
                    // waited seconds to be sure the user had finished, which felt
                    // like no answer.) The echo gate keeps her own voice out.
                    // Cleans the room's noise before OpenAI decides whether someone talks
                    NoiseReduction = this.settings.NoiseReduction ? new RealtimeNoiseReduction(RealtimeNoiseReductionKind.FarField) : null,
                    TurnDetection = new RealtimeServerVadTurnDetection {
                        DetectionThreshold = (float)Math.Clamp(this.settings.SpeechThreshold, 0, 1),
                        SilenceDuration = TimeSpan.FromMilliseconds(this.settings.EndOfTurnMs),
                        CreateResponseEnabled = true,
                        InterruptResponseEnabled = true,           // talking over her stops her
                    },
                },
                OutputAudioOptions = new RealtimeConversationSessionOutputAudioOptions {
                    AudioFormat = new RealtimePcmAudioFormat(),
                    Voice = new RealtimeVoice(this.assistant.ActiveVoice),
                },
            },
        };
        options.OutputModalities.Add(RealtimeOutputModality.Audio);
        foreach (var tool in this.assistant.Tools) {
            options.Tools.Add(tool);
        }
        return options;
    }

    // Ends this session; RunAsync opens the next one
    private void Reconnect(string reason) {
        Log.Write($"Connection lost: {reason}");
        this.sessionStop?.Cancel();
    }

    private async Task SendMicAsync(RealtimeSessionClient session, CancellationToken stop) {
        // 100 ms per message: few messages, still quick
        var buffer = new byte[AudioEngine.FrameSamples * 2 * 5];
        var filled = 0;
        await foreach (var frame in this.mic.Reader.ReadAllAsync(stop)) {
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(frame.AsSpan()).CopyTo(buffer.AsSpan(filled));
            filled += frame.Length * 2;
            if (filled == buffer.Length) {
                // Without a network a message waits for ever and nothing reports it
                try {
                    await session.SendInputAudioAsync(BinaryData.FromBytes(buffer.ToArray()), stop).WaitAsync(SendTimeout, stop);
                }
                catch (Exception e) when (!stop.IsCancellationRequested) {
                    this.Reconnect(e is TimeoutException ? "nothing gets through" : e.Message);
                    return;
                }
                Interlocked.Add(ref this.sentMs, buffer.Length / 2 * 1000 / AudioEngine.AgentRate);
                filled = 0;
            }
        }
    }

    private async Task HandleAsync(RealtimeSessionClient session, RealtimeServerUpdate update, CancellationToken stop) {
        switch (update) {
            case RealtimeServerUpdateSessionUpdated:
                this.StateChanged?.Invoke("listening");
                break;

            case RealtimeServerUpdateInputAudioBufferSpeechStopped stopped: {
                // How long after the user really stopped did OpenAI notice?
                // (the audio sent so far, minus where OpenAI says the speech ended)
                var lag = TimeSpan.FromMilliseconds(Interlocked.Read(ref this.sentMs)) - stopped.AudioEndTime;
                Log.Write($"(end of your turn noticed {lag.TotalSeconds:F1} s after you stopped)");
                this.userSpeaking = false;
                this.turnEnded = Environment.TickCount64;
                this.StartFillerTimer();
                break;
            }

            case RealtimeServerUpdateResponseOutputAudioDelta delta:
                this.PlayAnswer(delta.ItemId, delta.Delta.ToArray());
                break;

            case RealtimeServerUpdateResponseCreated:
                this.responseActive = true;
                break;

            case RealtimeServerUpdateResponseOutputItemAdded added
                when added.Item is RealtimeFunctionCallItem { FunctionName: Assistant.IgnoreNoise }:
                lock (this.speech) {
                    Interlocked.Increment(ref this.turn);   // noise, not a question: no filler either
                }
                break;

            case RealtimeServerUpdateInputAudioBufferSpeechStarted:
                this.userSpeaking = true;
                this.assistant.UserSpoke();
                lock (this.speech) {
                    Interlocked.Increment(ref this.turn);   // a filler still waiting is not wanted any more
                }
                // The user talks: if she is still speaking, stop her and say how much was heard
                if (this.speakingItem is { } item && this.audio.Pending > TimeSpan.Zero) {
                    // Heard so far, never more than the answer's audio (silence follows it)
                    var heard = Math.Clamp(this.audio.Position - this.speakingStart, 0, this.speakingFrames);
                    this.audio.StopSpeaking();
                    var heardTime = TimeSpan.FromSeconds((double)heard / AudioEngine.WireRate);
                    Log.Write($"(interrupted after {heardTime.TotalSeconds:F1} s)");
                    await session.TruncateItemAsync(item, 0, heardTime, stop);
                }
                this.speakingItem = null;
                this.StateChanged?.Invoke("listening");
                break;

            case RealtimeServerUpdateConversationItemInputAudioTranscriptionCompleted heardUser:
                Log.Write($"YOU: {heardUser.Transcript?.Trim()}");
                this.assistant.Heard("User", heardUser.Transcript?.Trim() ?? "");
                break;

            case RealtimeServerUpdateResponseOutputAudioTranscriptDone said: {
                var words = said.Transcript?.Trim() ?? "";
                Log.Write($"HER: {words}");
                this.assistant.Heard(this.assistant.SpeakerName, words);
                break;
            }

            case RealtimeServerUpdateResponseDone done:
                this.responseActive = false;
                // a response cut off by the user may hold half a function call: not run
                if (done.Response?.Status == RealtimeResponseStatus.Completed &&
                    done.Response.OutputItems.OfType<RealtimeFunctionCallItem>().ToList() is { Count: > 0 } calls) {
                    _ = this.RunToolsAsync(session, calls, stop);
                }
                if (done.Response?.Usage is { } usage) {
                    this.inputTokens += usage.InputTokenCount ?? 0;
                    this.outputTokens += usage.OutputTokenCount ?? 0;
                    var minutes = (DateTime.Now - this.started).TotalMinutes;
                    Log.Write($"(tokens this answer: in {usage.InputTokenCount} out {usage.OutputTokenCount}; " +
                              $"total in {this.inputTokens} out {this.outputTokens} in {minutes:F1} min)");
                }
                if (this.audio.Pending == TimeSpan.Zero) {
                    this.StateChanged?.Invoke("listening");
                }
                break;

            case RealtimeServerUpdateError error:
                Log.Write($"OpenAI error: {error.Error?.Code} {error.Error?.Message}");
                break;
        }
    }
}
