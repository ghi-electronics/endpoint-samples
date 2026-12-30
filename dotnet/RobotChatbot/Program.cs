// RobotChatbot: a desk robot's program, a hands-free voice assistant for
// Endpoint Domino24 in C#. Setup, wiring and the 3D files: Readme.md.
//
// Her face is on the screen from the start; the board brings up the network
// itself. Once the system (OpenAI Realtime) answers she greets you and
// listens. Until then she answers "Please wait, I'm connecting to the system"
// (Hybrid.cs).
//
//   Network:  a USB WiFi or USB Ethernet adapter, set up on the board (/config/network.json, enabled at boot)
//   Key:      your OpenAI API key in /config/openaikey.txt (on the SD card), never in the source
//   Settings: /config/chatbot.json (model, voice, volume, ...)
//   Rules:    Prompts/default_rule.md (language, greeting)
//   Memory:   /data/assistant/*.md (links, things to remember, schedules, history; Assistant/)
//   Audio:    ES8311 + ES7210 audio board on SAI2 (AudioEngine.cs)
//   Face:     video clips on the round 240x240 screen, SPI4 (Face/, wiring in Face/Gc9a01.cs)
//   LED:      on = not connected to the system yet (or lost it), off = connected; it never blinks

using System.Device.Gpio;
using Chatbot;
using GHIElectronics.Endpoint.Pins;

var settings = Settings.Load();

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => {
    try {
        stop.Cancel();
    }
    catch (ObjectDisposedException) {
        // already ending
    }
};

using var gpio = new GpioController(new EPDomino24.Gpio.Driver());
var led = EPDomino24.Gpio.Led;
gpio.OpenPin(led, PinMode.Output);
gpio.Write(led, PinValue.High);     // on until connected

// ---- Her face: on the round screen from the start ----
var voiceTimeline = new VoiceTimeline();
Prompts.LogSummary();
var cast = Cast.Load(settings);     // the assistants on this device; the first one is shown
Log.Write($"Assistants: {string.Join(", ", cast.All.Select(p => $"{p.Name} ({p.Id}, voice {p.Voice})"))}; showing {cast.Active.Name}");
using var screen = settings.Face ? new Gc9a01(gpio) : null;
using var face = screen is not null ? FacePlayer.TryStart(cast.Active.Folder, voiceTimeline, screen) : null;
if (face is not null) {
    cast.Changed += persona => face.Switch(persona.Folder);
}

// ---- Audio up early, so "please wait" can play while the network and the
//      system are still coming up ----
using var audio = new AudioEngine(settings, gpio);
if (face is not null) {
    audio.Timeline = voiceTimeline;
    face.Position = () => audio.Position;
}

// ---- "Please wait" face (optional): a dedicated "waiting" character, shown
//      until the assistant is ready to talk ----
var waitingCharacterFolder = Cast.WaitingFolder();
if (waitingCharacterFolder is not null) {
    face?.Switch(waitingCharacterFolder);
    Log.Write($"Waiting character: {Path.GetFileName(waitingCharacterFolder)}");
}

// ---- Online when the system answers, waiting until then (Hybrid.cs) ----
var hybrid = new Hybrid(settings, audio, cast, new VoiceClips(audio));
audio.MicFrame += hybrid.PushMicFrame;
if (face is not null) {
    hybrid.Thinking += face.Think;
}
var showing = waitingCharacterFolder is null;   // no "waiting" face: already on cast.Active
hybrid.Ready += () => {
    gpio.Write(led, PinValue.Low);      // connected
    if (!showing) {
        showing = true;
        face?.Switch(cast.Active.Folder);
    }
};
var state = "offline";
hybrid.StateChanged += s => {
    if (s != state) {
        state = s;
        Log.Write($"[{s}]");
        if (s is "offline" or "connecting") {
            gpio.Write(led, PinValue.High);
        }
        if (s == "ready") {
            face?.Play("smile");     // she greets a second later
        }
    }
};

Log.Write("Starting: connecting to the system (Ctrl+C to stop)");
try {
    await hybrid.RunAsync(stop.Token);
}
catch (OperationCanceledException) {
}
gpio.Write(led, PinValue.Low);
if (face is not null) {
    face.Position = null;   // the audio engine is closed first
}
Log.Write("Stopped");
return 0;
