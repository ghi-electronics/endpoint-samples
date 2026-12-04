// The board's user LED: on, off, blinking or a heartbeat. Blinking and the
// heartbeat run on their own thread until the LED is told something else.

using System.Device.Gpio;

namespace VoiceControl;

internal sealed class Led : IDisposable {
    // How long the LED is on, off, on, off... in one round of each pattern (ms)
    private static readonly int[] Blinking = [250, 250];
    private static readonly int[] Heartbeat = [100, 150, 100, 650];

    private readonly GpioController gpio;
    private readonly int pin;
    private readonly PinValue onValue;
    private CancellationTokenSource? patternStop;
    private Thread? pattern;

    /// <param name="activeLow">true when the LED lights with the pin low (the EPN128's LED)</param>
    public Led(GpioController gpio, int pin, bool activeLow) {
        this.gpio = gpio;
        this.pin = pin;
        this.onValue = activeLow ? PinValue.Low : PinValue.High;
        gpio.OpenPin(pin, PinMode.Output);
        this.Mode = LedMode.Off;
    }

    public LedMode Mode {
        get;
        set {
            this.StopPattern();
            field = value;
            switch (value) {
                case LedMode.On: this.Write(true); break;
                case LedMode.Off: this.Write(false); break;
                case LedMode.Blinking: this.StartPattern(Blinking); break;
                case LedMode.Heartbeat: this.StartPattern(Heartbeat); break;
            }
        }
    }

    private void Write(bool on) => this.gpio.Write(this.pin, on ? this.onValue : !this.onValue);

    private void StartPattern(int[] times) {
        var stop = this.patternStop = new CancellationTokenSource();
        this.pattern = new Thread(() => {
            while (true) {
                for (var i = 0; i < times.Length; i++) {
                    this.Write(i % 2 == 0);
                    if (stop.Token.WaitHandle.WaitOne(times[i])) {
                        return;
                    }
                }
            }
        }) { IsBackground = true, Name = "led" };
        this.pattern.Start();
    }

    private void StopPattern() {
        this.patternStop?.Cancel();
        this.pattern?.Join();
        this.patternStop?.Dispose();
        this.patternStop = null;
        this.pattern = null;
    }

    public void Dispose() {
        this.StopPattern();
        this.Write(false);
        this.gpio.ClosePin(this.pin);
    }
}
