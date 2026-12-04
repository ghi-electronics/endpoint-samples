// VoiceControl - turn a servo and the LED by voice on the EPN128, with no
// network: the speech is understood on the board, and the answers are
// recordings that ship with the program.
//
//   "Turn the servo to 50 degrees"   ->  the servo turns, "The servo is now at 50 degrees."
//   "Turn the LED on" / "off"        ->  "The LED is on now." / "The LED is off now."
//   "Blink the LED" (or "toggle")    ->  "The LED is blinking now."
//   "LED heartbeat"                  ->  "The LED is doing a heartbeat now."
//
// Wiring: a USB sound card with a speaker and a microphone in the USB host
// port. The servo's signal (orange) to PD8, its + (red) to a separate 5 V
// supply, its - (brown) to that supply's ground and to the board's GND. Do
// not power the servo from the board: its motor pulls more current than the
// board's 5 V can give while it moves.
//
// What this does, in order:
//   1. The LED (off) and the servo (50 Hz PWM on PD8, at 90 degrees).
//   2. Loads the speech model (Models/speech, a few seconds).
//   3. Waits for a USB sound card (UsbHostController), opens its speaker and
//      microphone (SoundPlayback, SoundRecording) and sets their volumes.
//   4. Listens. Each sentence heard is turned into a command (Commands.cs),
//      done, then answered (Replies.cs). Anything else gets "I'm Endpoint
//      OS ... in offline mode" with the list of commands. While the board speaks, the
//      microphone is not listened to, so it never hears itself.

using System.Device.Gpio;
using System.Runtime.InteropServices;

using GHIElectronics.Endpoint.Core;
using GHIElectronics.Endpoint.Devices.Sound;
using GHIElectronics.Endpoint.Devices.UsbHost;
using GHIElectronics.Endpoint.Pins;

using VoiceControl;

const int ServoPin = EPN128.Pwm.Pin.PD8;
const int SpeakerVolume = 80;           // % of the sound card's own range
const int MicrophoneRate = 16000;       // the speech model's own rate: the sound card converts to it
const int MicrophoneVolume = 80;        // % gain: higher clips when spoken into from close by
// Sentences that are no command get "I'm in offline mode..." from this many
// words on: shorter ones are mostly noise the speech model took for a word
const int WordsForOfflineAnswer = 2;

using var stop = new CancellationTokenSource();
using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop.Cancel(); });
using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Cancel(); });

Console.WriteLine("VoiceControl starting");

// -- 1. The LED and the servo ----------------------------------------------------

using var gpio = new GpioController(new EPN128.Gpio.Driver());
using var led = new Led(gpio, EPN128.Gpio.Led, activeLow: true);
using var servo = new Servo(ServoPin, 90);
Console.WriteLine("Servo on PD8 at 90 degrees, LED off");

// -- 2. The speech model -----------------------------------------------------------

Console.WriteLine("Loading the speech model");
using var speech = new SpeechToText(Path.Combine(AppContext.BaseDirectory, "Models", "speech"), MicrophoneRate);

// -- 3. The sound card ---------------------------------------------------------------

Console.WriteLine("Waiting for a USB sound card");
using var usb = UsbHostController.GetDefault();
using var soundCardFound = new ManualResetEventSlim();
string? device = null;
usb.ConnectionChanged += (_, e) => {
    if (e.DeviceStatus == DeviceConnectionStatus.Connected && e.Type == DeviceType.Audio && device is null) {
        device = e.DeviceName;
        soundCardFound.Set();
    }
};
usb.Enable();   // the devices already plugged in are reported too
try {
    soundCardFound.Wait(stop.Token);
}
catch (OperationCanceledException) {
    return;
}
Console.WriteLine($"Sound card: {device}");

using var playback = new SoundPlayback(device!, Voice.SampleRate, 1);
playback.Volume = SpeakerVolume;
playback.Start();
using var recording = new SoundRecording(device!, MicrophoneRate, 1);
recording.Volume = MicrophoneVolume;
var voice = new Voice(playback);

// -- 4. Listen, do, answer ------------------------------------------------------------

voice.Say(Replies.Ready);
playback.WaitUntilPlayed(TimeSpan.FromSeconds(30));
Console.WriteLine("Listening. Ctrl+C stops.");

// The microphone is read on its own thread into a queue, so a slow moment of
// the speech model never loses sound. While the board speaks, and in the
// room's echo right after, the microphone is not passed on: the queue gets a
// null instead, meaning "start listening afresh".
using var heard = new System.Collections.Concurrent.BlockingCollection<short[]?>();
var microphone = new Thread(() => {
    var overruns = 0;
    var listenFrom = 0L;
    try {
        recording.Start();
        while (!stop.IsCancellationRequested) {
            var frame = new short[MicrophoneRate / 50];         // 20 ms
            recording.Read(frame);
            if (recording.Overruns != overruns) {
                overruns = recording.Overruns;
                Console.WriteLine("(the microphone lost sound: the program fell behind)");
            }
            if (playback.Pending > TimeSpan.Zero) {
                listenFrom = Environment.TickCount64 + 250;
            } else if (listenFrom == 0) {
                heard.Add(frame);
            } else if (Environment.TickCount64 >= listenFrom) {
                listenFrom = 0;
                heard.Add(null);
            }
        }
    }
    catch (TimeoutException) {
        Console.WriteLine("The sound card stopped (unplugged?)");
    }
    heard.CompleteAdding();
}) { IsBackground = true, Name = "microphone", Priority = ThreadPriority.AboveNormal };
microphone.Start();

foreach (var frame in heard.GetConsumingEnumerable()) {
    if (frame is null) {
        speech.Restart();
        continue;
    }
    if (speech.Accept(frame) is not { } sentence) {
        continue;
    }
    var command = Commands.Parse(sentence);
    // "late": sound still waiting in the queue, so how far behind the speech model is
    Console.WriteLine($"Heard: {sentence}{(command is null ? "  (no command)" : "")}  ({heard.Count * 0.02:F1} s late)");
    switch (command) {
        case ServoCommand c:
            servo.Degrees = c.Degrees;
            voice.Say(Replies.Servo(c.Degrees));
            break;
        case OutOfRangeCommand:
            voice.Say(Replies.OutOfRange);
            break;
        case LedCommand c:
            led.Mode = c.Mode;
            voice.Say(Replies.Led(c.Mode));
            break;
        case UnclearCommand:
            voice.Say(Replies.NotUnderstood);
            break;
        case null when sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= WordsForOfflineAnswer:
            voice.Say(Replies.Offline);
            break;
    }
}
microphone.Join();
recording.Stop();
playback.WaitUntilPlayed(TimeSpan.FromSeconds(5));
Console.WriteLine("VoiceControl done");
