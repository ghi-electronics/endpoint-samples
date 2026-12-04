// What a spoken sentence asks for. The speech model writes what it heard in
// upper case words ("TURN THE SERVO TO FIFTY DEGREES"); this finds the command
// in it, in two steps:
//
// 1. By its words:
//      servo:  a number of degrees, with "servo", "degrees" or a verb such as
//              "turn": "servo to fifty", "ninety degrees", "turn to one twenty".
//              "center" or "middle" is 90.
//      LED:    "LED" or "light" with on, off, blink (or toggle, flash) or
//              heartbeat (or pulse); "blink" and "heartbeat" work alone too, and
//              "turn on" / "turn off" with no number.
// 2. When that finds nothing clear, by its letters: the small speech model
//    often gets a word nearly right ("TURN THE LETON", "SERVAL TO FIFTY"), so
//    the sentence is compared letter by letter with every way of saying every
//    command, and the closest one counts when only a few letters differ.
//
// A sentence close to no command is ignored (someone talking nearby). One that
// names the servo or the LED but asks nothing clear gets "Sorry, I didn't get that".

namespace VoiceControl;

internal enum LedMode { On, Off, Blinking, Heartbeat }

internal abstract record Command;

/// <summary>Turn the servo to this angle (0 to 180)</summary>
internal sealed record ServoCommand(int Degrees) : Command;

/// <summary>An angle the servo cannot reach</summary>
internal sealed record OutOfRangeCommand(int Degrees) : Command;

internal sealed record LedCommand(LedMode Mode) : Command;

/// <summary>About the servo or the LED, but no clear request</summary>
internal sealed record UnclearCommand : Command;

internal static class Commands {
    // The words that name each part. The speech model hears "servo" as
    // "SERVER" or "SERVICE" now and then, so any word starting "SERV" counts.
    private static readonly HashSet<string> LedWords = ["LED", "LEDS", "LIGHT", "LIGHTS", "LAMP"];
    private static readonly HashSet<string> Verbs = ["TURN", "SET", "MOVE", "ROTATE", "GO", "PUT", "POINT"];

    // What the speech model hears instead of a word (see "Heard:" in the
    // output), corrected before anything else
    private static readonly Dictionary<string, string> HeardAs = new() {
        ["LET"] = "LED", ["LEAD"] = "LED", ["LETS"] = "LED",
        ["TUNED"] = "TURN", ["TURNED"] = "TURN", ["TURNS"] = "TURN", ["TERN"] = "TURN",
    };
    private static readonly HashSet<string> BlinkWords = ["BLINK", "BLINKING", "BLINKS", "TOGGLE", "TOGGLING", "FLASH", "FLASHING"];
    private static readonly HashSet<string> HeartbeatWords = ["HEARTBEAT", "HEART", "BEAT", "BEATING", "PULSE", "PULSING"];
    private static readonly HashSet<string> CenterWords = ["CENTER", "CENTRE", "MIDDLE"];

    private static readonly Dictionary<string, int> Units = new() {
        ["ZERO"] = 0, ["OH"] = 0, ["ONE"] = 1, ["TWO"] = 2, ["THREE"] = 3, ["FOUR"] = 4, ["FIVE"] = 5,
        ["SIX"] = 6, ["SEVEN"] = 7, ["EIGHT"] = 8, ["NINE"] = 9,
    };
    private static readonly Dictionary<string, int> Teens = new() {
        ["TEN"] = 10, ["ELEVEN"] = 11, ["TWELVE"] = 12, ["THIRTEEN"] = 13, ["FOURTEEN"] = 14,
        ["FIFTEEN"] = 15, ["SIXTEEN"] = 16, ["SEVENTEEN"] = 17, ["EIGHTEEN"] = 18, ["NINETEEN"] = 19,
    };
    private static readonly Dictionary<string, int> Tens = new() {
        ["TWENTY"] = 20, ["THIRTY"] = 30, ["FORTY"] = 40, ["FOURTY"] = 40, ["FIFTY"] = 50,
        ["SIXTY"] = 60, ["SEVENTY"] = 70, ["EIGHTY"] = 80, ["NINETY"] = 90,
    };

    /// <summary>The command in a sentence, or null when it asks nothing of the servo or the LED</summary>
    public static Command? Parse(string sentence) {
        var byWords = ByWords(sentence);
        return byWords is null or UnclearCommand ? Closest(sentence) ?? byWords : byWords;
    }

    private static Command? ByWords(string sentence) {
        var words = Words(sentence);
        bool Has(Func<string, bool> test) => words.Any(test);

        var led = Has(LedWords.Contains);
        var servo = Has(w => w.StartsWith("SERV", StringComparison.Ordinal) || w == "MOTOR");
        var degreesWord = Has(w => w.StartsWith("DEGREE", StringComparison.Ordinal));
        var number = Number(words);

        // The LED: "LED"/"light" or a word only the LED does
        var heartbeat = Has(HeartbeatWords.Contains);
        var blink = Has(BlinkWords.Contains);
        if (heartbeat) {
            return new LedCommand(LedMode.Heartbeat);
        }
        if (blink) {
            return new LedCommand(LedMode.Blinking);
        }
        if (led || (!servo && number is null && Has(w => w is "TURN" or "SWITCH"))) {
            if (words.Contains("OFF")) {
                return new LedCommand(LedMode.Off);
            }
            if (words.Contains("ON")) {
                return new LedCommand(LedMode.On);
            }
            if (led) {
                return new UnclearCommand();
            }
        }

        // The servo: a number with "servo", "degrees" or a verb
        if (number is { } degrees && (servo || degreesWord || Has(Verbs.Contains))) {
            return degrees is >= 0 and <= 180 ? new ServoCommand(degrees) : new OutOfRangeCommand(degrees);
        }
        if (servo || degreesWord) {
            return Has(CenterWords.Contains) ? new ServoCommand(90) : new UnclearCommand();
        }
        return null;
    }

    // Upper case words; "L E D" (spelled out) becomes "LED"
    private static List<string> Words(string sentence) {
        var words = sentence.ToUpperInvariant()
            .Split((char[])[' ', '.', ',', '?', '!', '-', '\''], StringSplitOptions.RemoveEmptyEntries).ToList();
        for (var i = 0; i < words.Count; i++) {
            if (HeardAs.TryGetValue(words[i], out var meant)) {
                words[i] = meant;
            }
        }
        for (var i = 0; i + 2 < words.Count; i++) {
            if (words[i] == "L" && words[i + 1] == "E" && words[i + 2] == "D") {
                words[i] = "LED";
                words.RemoveRange(i + 1, 2);
            }
        }
        return words;
    }

    private static bool IsNumberWord(string w) =>
        Units.ContainsKey(w) || Teens.ContainsKey(w) || Tens.ContainsKey(w) || w == "HUNDRED" || w.All(char.IsAsciiDigit);

    // The number of degrees: the run of number words just before "degrees",
    // else the last run in the sentence. "and" and "a" are allowed inside a
    // run ("a hundred and twenty").
    private static int? Number(List<string> words) {
        var runs = new List<(int End, List<string> Run)>();
        List<string>? run = null;
        for (var i = 0; i < words.Count; i++) {
            var w = words[i];
            var joins = (w == "AND" && run is not null && i + 1 < words.Count && IsNumberWord(words[i + 1])) ||
                        (w == "A" && i + 1 < words.Count && words[i + 1] == "HUNDRED");
            if (IsNumberWord(w) && !(w == "OH" && run is null)) {
                (run ??= []).Add(w);
            } else if (joins) {
                run ??= [];
            } else if (run is not null) {
                runs.Add((i, run));
                run = null;
            }
        }
        if (run is not null) {
            runs.Add((words.Count, run));
        }
        runs.RemoveAll(r => r.Run.Count == 0);
        if (runs.Count == 0) {
            return null;
        }
        var before = runs.FindLast(r => r.End < words.Count && words[r.End].StartsWith("DEGREE", StringComparison.Ordinal));
        return Value(before.Run ?? runs[^1].Run);
    }

    private static int? Value(List<string> run) {
        // "to" is often heard as "TWO": "SERVO TWO FIFTY" is "servo to fifty".
        // A number that starts with "two" and goes on without "hundred" would
        // be 200 or more anyway, so the "two" is dropped.
        if (run.Count > 1 && run[0] == "TWO" && run[1] != "HUNDRED") {
            run = run[1..];
        }
        // "one twenty", "one eighty", "one oh five": said as 120, 180, 105
        if (run.Count > 1 && run[0] == "ONE" && (Tens.ContainsKey(run[1]) || Teens.ContainsKey(run[1]) || run[1] == "OH")) {
            return 100 + Value(run[1..]);
        }
        var total = 0;
        foreach (var w in run) {
            if (w == "HUNDRED") {
                total = (total == 0 ? 1 : total) * 100;
            } else if (Units.TryGetValue(w, out var u)) {
                total += u;
            } else if (Teens.TryGetValue(w, out var t)) {
                total += t;
            } else if (Tens.TryGetValue(w, out var n)) {
                total += n;
            } else if (int.TryParse(w, out var d)) {
                total += d;
            }
        }
        return total;
    }

    // ---- 2. By letters

    // The ways of saying each command, letters only. A sentence may hold more
    // words around one ("please turn the LED on now"), so these are only the
    // command's own words; none is shorter than MinimumLetters, so a short
    // word heard by chance never counts.
    private const int MinimumLetters = 8;

    private static readonly Lazy<(string Letters, Command Command)[]> Phrases = new(() => {
        var list = new List<(string, Command)>();
        void Add(Command command, params string[] phrases) {
            foreach (var phrase in phrases) {
                var letters = Letters(phrase);
                if (letters.Length >= MinimumLetters) {
                    list.Add((letters, command));
                }
            }
        }
        Add(new LedCommand(LedMode.On), "TURN THE LED ON", "TURN ON THE LED", "THE LED ON", "SWITCH THE LED ON",
            "TURN THE LIGHT ON", "TURN ON THE LIGHT");
        Add(new LedCommand(LedMode.Off), "TURN THE LED OFF", "TURN OFF THE LED", "THE LED OFF", "SWITCH THE LED OFF",
            "TURN THE LIGHT OFF", "TURN OFF THE LIGHT");
        Add(new LedCommand(LedMode.Blinking), "BLINK THE LED", "LED BLINKING", "TOGGLE THE LED", "MAKE THE LED BLINK");
        Add(new LedCommand(LedMode.Heartbeat), "LED HEARTBEAT", "HEARTBEAT", "THE LED HEARTBEAT");
        for (var degrees = 0; degrees <= 180; degrees++) {
            foreach (var number in Spoken(degrees)) {
                Add(new ServoCommand(degrees), $"SERVO TO {number}", $"SERVO TO {number} DEGREES", $"SERVO {number} DEGREES",
                    $"TURN TO {number} DEGREES", $"{number} DEGREES");
            }
        }
        return list.ToArray();
    });

    // The closest command: at most a quarter of its letters differ, and no
    // other command is as close
    private static Command? Closest(string sentence) {
        var heard = Letters(sentence);
        if (heard.Length == 0) {
            return null;
        }
        Command? best = null;
        int bestDistance = int.MaxValue, bestLength = 0;
        var tie = false;
        foreach (var (letters, command) in Phrases.Value) {
            var distance = DistanceWithin(letters, heard);
            if (distance > letters.Length / 4) {
                continue;
            }
            // Closer wins; as close and longer wins ("FIFTY FIVE" over "FIFTY")
            if (distance < bestDistance || (distance == bestDistance && letters.Length > bestLength)) {
                tie = false;
                (best, bestDistance, bestLength) = (command, distance, letters.Length);
            } else if (distance == bestDistance && letters.Length == bestLength && command != best) {
                tie = true;
            }
        }
        return tie ? new UnclearCommand() : best;
    }

    private static string Letters(string text) => new(text.ToUpperInvariant().Where(char.IsAsciiLetterUpper).ToArray());

    // How many letters must change (be added, dropped or replaced) for the
    // phrase to appear somewhere in the sentence: anything before or after it is free
    private static int DistanceWithin(string phrase, string sentence) {
        var previous = new int[sentence.Length + 1];
        var current = new int[sentence.Length + 1];
        for (var i = 1; i <= phrase.Length; i++) {
            current[0] = i;
            for (var j = 1; j <= sentence.Length; j++) {
                var replace = previous[j - 1] + (phrase[i - 1] == sentence[j - 1] ? 0 : 1);
                current[j] = Math.Min(replace, Math.Min(previous[j], current[j - 1]) + 1);
            }
            (previous, current) = (current, previous);
        }
        return previous.Min();
    }

    // The ways a number of degrees is said: "fifty five"; "one hundred twenty",
    // "one hundred and twenty", "one twenty"; "one oh five"
    private static IEnumerable<string> Spoken(int n) {
        string Under100(int x) {
            var unit = Units.First(u => u.Value == x % 10 && u.Key != "OH").Key;
            return x < 10 ? unit
                : x < 20 ? Teens.First(t => t.Value == x).Key
                : Tens.First(t => t.Value == x / 10 * 10 && t.Key != "FOURTY").Key + (x % 10 == 0 ? "" : " " + unit);
        }
        if (n < 100) {
            yield return Under100(n);
            yield break;
        }
        var rest = n - 100;
        if (rest == 0) {
            yield return "ONE HUNDRED";
            yield return "A HUNDRED";
            yield break;
        }
        yield return $"ONE HUNDRED {Under100(rest)}";
        yield return $"ONE HUNDRED AND {Under100(rest)}";
        yield return rest < 10 ? $"ONE OH {Under100(rest)}" : $"ONE {Under100(rest)}";
    }
}
