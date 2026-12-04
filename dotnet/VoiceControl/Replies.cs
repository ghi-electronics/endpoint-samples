// Every sentence the board says. They are recorded once on the PC by
// make-voice.cmd (in the project folder) into Voice/, and ship with the
// program, so the board talks with no network.
//
// A clip's file name holds a hash of its words, the voice and the speaking
// style: after any change here, the old clip no longer matches and
// make-voice records it again. Shared with Tools/MakeVoice, which records them.

namespace VoiceControl;

internal static class Replies {
    /// <summary>The voice that records the sentences (an OpenAI speech voice)</summary>
    public const string Voice = "sage";

    /// <summary>How the voice speaks them</summary>
    public const string Style =
        "Speak as a friendly, clear assistant confirming what was just done: natural, calm and short, not like a narrator.";

    /// <summary>The folder of the recordings, next to the program</summary>
    public const string Folder = "Voice";

    public static readonly Reply Ready = new("ready",
        "Hello. Connect the servo's signal wire to pin P D 8. I can turn the LED on or off, make it blink or show a heartbeat, " +
        "and turn the servo from 0 to 180 degrees. For example, say: turn the servo to 90 degrees.");
    public static readonly Reply LedOn = new("led-on", "The LED is on now.");
    public static readonly Reply LedOff = new("led-off", "The LED is off now.");
    public static readonly Reply LedBlinking = new("led-blinking", "The LED is blinking now.");
    public static readonly Reply LedHeartbeat = new("led-heartbeat", "The LED is doing a heartbeat now.");
    public static readonly Reply OutOfRange = new("out-of-range", "The servo turns from 0 to 180 degrees.");
    public static readonly Reply NotUnderstood = new("not-understood",
        "Sorry, I didn't get that. You can say: turn the servo to 90 degrees, or turn the LED on.");
    public static readonly Reply Offline = new("offline",
        "I'm Endpoint OS, running on Nuvoton. I'm in offline mode, so for now I can turn the LED on or off, " +
        "make it blink or show a heartbeat, and turn the servo from 0 to 180 degrees.");

    /// <summary>The sentence for a servo angle, 0 to 180</summary>
    public static Reply Servo(int degrees) =>
        new($"servo-{degrees}", degrees == 1 ? "The servo is now at 1 degree." : $"The servo is now at {degrees} degrees.");

    /// <summary>The sentence for an LED mode</summary>
    public static Reply Led(LedMode mode) => mode switch {
        LedMode.On => LedOn,
        LedMode.Off => LedOff,
        LedMode.Blinking => LedBlinking,
        _ => LedHeartbeat,
    };

    /// <summary>Every sentence: what make-voice records</summary>
    public static IEnumerable<Reply> All() {
        yield return Ready;
        yield return LedOn;
        yield return LedOff;
        yield return LedBlinking;
        yield return LedHeartbeat;
        yield return OutOfRange;
        yield return NotUnderstood;
        yield return Offline;
        for (var degrees = 0; degrees <= 180; degrees++) {
            yield return Servo(degrees);
        }
    }

}

/// <summary>One sentence the board says. Key: a short name, the start of its recording's file name.</summary>
internal sealed record Reply(string Key, string Text) {
    /// <summary>Its recording, relative to the program's folder: Voice/&lt;key&gt;-&lt;hash&gt;.wav</summary>
    public string File {
        get {
            var hash = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(this.Text.Trim() + "\n" + Replies.Voice + "\n" + Replies.Style.Trim()));
            return Path.Combine(Replies.Folder, $"{this.Key}-{Convert.ToHexString(hash)[..8].ToLowerInvariant()}.wav");
        }
    }
}
