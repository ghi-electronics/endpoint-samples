// The date and time. The board has no battery clock: after a power cycle it
// starts in the year 2000 until something sets it, so the chatbot asks a time
// server (SNTP) at startup. The time zone comes from the zoneinfo files
// shipped with the program (the board's firmware has none).

using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Chatbot;

internal sealed class Clock {
    private const int OldestPlausibleYear = 2026;
    private readonly TimeZoneInfo zone;

    public Clock(string timeZone) {
        var folder = Path.Combine(AppContext.BaseDirectory, "zoneinfo");
        if (OperatingSystem.IsLinux() && Directory.Exists(folder)) {
            Environment.SetEnvironmentVariable("TZDIR", folder);
        }
        try {
            this.zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) {
            Log.Write($"Unknown time zone \"{timeZone}\": using UTC");
            this.zone = TimeZoneInfo.Utc;
        }
    }

    public string Zone => this.zone.Id;

    /// <summary>False: the date is not known, so schedules must not be changed</summary>
    public bool IsSet => DateTime.UtcNow.Year >= OldestPlausibleYear;

    /// <summary>The local date and time</summary>
    public DateTime Now => this.Local(DateTime.UtcNow);

    public DateOnly Today => DateOnly.FromDateTime(this.Now);

    public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), this.zone);

    /// <summary>Asks a time server and sets the board's clock; false if no server answered</summary>
    public async Task<bool> SyncAsync(CancellationToken stop) {
        foreach (var server in new[] { "pool.ntp.org", "time.google.com", "time.cloudflare.com" }) {
            try {
                var now = await AskAsync(server, stop);
                var wrong = now - DateTime.UtcNow;
                if (Math.Abs(wrong.TotalSeconds) > 1 && OperatingSystem.IsLinux()) {
                    var time = new TimeSpec {
                        Seconds = (nint)new DateTimeOffset(now).ToUnixTimeSeconds(),
                        Nanoseconds = now.Millisecond * 1_000_000,
                    };
                    if (clock_settime(0, ref time) != 0) {
                        Log.Write($"Cannot set the clock (error {Marshal.GetLastPInvokeError()})");
                        return false;
                    }
                    Log.Write($"Clock set from {server}");
                }
                return true;
            }
            catch (Exception e) when (e is SocketException or InvalidDataException or OperationCanceledException && !stop.IsCancellationRequested) {
                Log.Write($"Time server {server}: {e.Message}");
            }
        }
        return false;
    }

    // SNTP (RFC 4330): one 48-byte question and answer
    private static async Task<DateTime> AskAsync(string server, CancellationToken stop) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var udp = new UdpClient();
        udp.Connect(server, 123);
        var question = new byte[48];
        question[0] = 0x23;                          // version 4, client
        Random.Shared.NextBytes(question.AsSpan(40, 8));   // the server sends this back: proves the answer is ours
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        await udp.SendAsync(question, timeout.Token);
        var answer = (await udp.ReceiveAsync(timeout.Token)).Buffer;
        var roundTrip = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        if (answer.Length < 48 || (answer[0] & 7) != 4 || answer[1] == 0 || !answer.AsSpan(24, 8).SequenceEqual(question.AsSpan(40, 8))) {
            throw new InvalidDataException("not a valid answer");
        }
        var seconds = BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(40));
        var fraction = BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(44));
        var time = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds + fraction / 4294967296.0) + roundTrip / 2;
        if (time.Year < OldestPlausibleYear) {
            throw new InvalidDataException("the server's time is not plausible");
        }
        return time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec {
        public nint Seconds;
        public nint Nanoseconds;
    }

    [DllImport("libc.so.6", SetLastError = true)]
    private static extern int clock_settime(int clock, ref TimeSpec time);
}
