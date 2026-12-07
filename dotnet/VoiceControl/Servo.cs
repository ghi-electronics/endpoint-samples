// A hobby servo on a PWM pin. It reads one pulse every 20 ms (50 Hz); the
// pulse's width sets the angle.

using System.Device.Pwm;
using GHIElectronics.Endpoint.Core;

namespace VoiceControl;

internal sealed class Servo : IDisposable {
    // The pulse widths at the two ends. 0.5 ms and 2.5 ms turn most hobby
    // servos (SG90, MG90S) through a full half turn: narrow them if yours
    // buzzes at an end, swap them if it turns the other way. Swapped here:
    // the demo's servo is mounted the other way round.
    private const double PulseAt0DegreesMs = 2.5;
    private const double PulseAt180DegreesMs = 0.5;
    private const int Frequency = 50;
    private const double PeriodMs = 1000.0 / Frequency;

    private readonly int pin;
    private readonly PwmChannel channel;

    public Servo(int pin, int degrees) {
        this.pin = pin;
        PwmController.Initialize(pin);
        this.channel = PwmChannel.Create(PwmController.GetChipId(pin), PwmController.GetChannelId(pin), Frequency, DutyCycle(degrees));
        this.channel.Start();
        this.Degrees = degrees;
    }

    /// <summary>The angle, 0 to 180</summary>
    public int Degrees {
        get;
        set {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 180);
            this.channel.DutyCycle = DutyCycle(value);
            field = value;
        }
    }

    private static double DutyCycle(int degrees) =>
        (PulseAt0DegreesMs + (PulseAt180DegreesMs - PulseAt0DegreesMs) * degrees / 180.0) / PeriodMs;

    public void Dispose() {
        this.channel.Stop();
        this.channel.Dispose();
        PwmController.UnInitialize(this.pin);
    }
}
