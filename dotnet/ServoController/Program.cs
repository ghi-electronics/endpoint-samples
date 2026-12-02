// ServoController - drives a hobby servo (Tower Pro SG90 micro servo) from a
// touch slider on the EP-Domino24 7" 800x480 display.
//
//   Slider 0 to 100 %  ->  servo 0 to 180 degrees
//   The half-circle gauge's needle shows the angle sent to the servo.
//
// Wiring: servo signal (orange) to PA3 (PWM, TIM2 channel 4, mikroBUS #1 PWM),
// servo + (red) to 5 V, servo - (brown) to GND.
//
// What this does, in order:
//   1. Sets up the 800x480 panel (DisplayController.SetSettings) and turns
//      it on (Enable).
//   2. Starts a 50 Hz PWM on PA3, the servo's control signal.
//   3. UI.Initialize() wires the UI to the display; the panel's FT5xx6 touch
//      chip feeds the UI through TouchBridge.
//   4. Builds the screen: the dial artwork, the needle and the lit arc (drawn
//      by Dial.cs), the angle as text, and the slider. Moving the slider moves
//      the servo at once, and the needle swings after it.

using System.Device.Gpio;
using System.Device.Pwm;
using System.Runtime.InteropServices;

using GHIElectronics.Endpoint.Core;
using GHIElectronics.Endpoint.Devices.Display;
using GHIElectronics.Endpoint.Drivers.FocalTech.FT5xx6;
using GHIElectronics.Endpoint.Pins;
using GHIElectronics.Endpoint.UI;

// GHIElectronics.Endpoint.UI has an Image widget of its own, so the decoder
// from GHIElectronics.Endpoint.Drawing is brought in under its own name.
using Image = GHIElectronics.Endpoint.Drawing.Image;

const int Width = 800;
const int Height = 480;

// The servo's signal pin
const int ServoPin = EPDomino24.Pwm.Pin.PA3;

// A hobby servo reads one pulse every 20 ms (50 Hz); the pulse width sets the
// angle. These two widths are the SG90's ends, chosen so the horn turns the
// same way as the gauge's needle (a longer pulse turns an SG90
// counterclockwise, the needle goes clockwise): swap them if your servo turns
// the other way, and adjust them if it does not reach a full half turn or
// buzzes at an end.
const double PulseAt0DegreesMs = 2.4;
const double PulseAt180DegreesMs = 0.5;
const int ServoFrequency = 50;
const double PeriodMs = 1000.0 / ServoFrequency;

using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; UI.Stop(); });
using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; UI.Stop(); });

Console.WriteLine("ServoController starting");

// -- 1. The display: the EP-Domino24's 7" 800x480 panel --------------------------

DisplayController.SetSettings(new DisplaySettings {
    Type = DisplayType.Parallel,
    EnableAtBoot = false,
    Backlight = new BacklightSettings {
        Pin = EPDomino24.Backlight,
        ActivePolarity = SignalPolarity.ActiveHigh,
    },
    Parallel = new ParallelLcdSettings {
        Width = Width,
        Height = Height,
        PixelClockHz = 33_000_000,
        HFrontPorch = 40,
        HSync = 48,
        HBackPorch = 88,
        VFrontPorch = 13,
        VSync = 3,
        VBackPorch = 32,
        BitsPerPixel = 16,
        DataEnablePolarity = SignalPolarity.ActiveHigh,
        // This panel reads the pixel data on the falling edge of the pixel clock
        PixelClockEdge = ClockEdge.Falling,
    },
});

using var display = DisplayController.GetDefault()
    ?? throw new InvalidOperationException("The display settings were not applied");
display.Enable();
Console.WriteLine($"Display: {display.Width}x{display.Height}");

// -- 2. The servo's PWM signal -------------------------------------------------

PwmController.Initialize(ServoPin);
using var servo = PwmChannel.Create(
    PwmController.GetChipId(ServoPin),
    PwmController.GetChannelId(ServoPin),
    ServoFrequency,
    DutyCycleFor(90));
servo.Start();
Console.WriteLine("Servo: 50 Hz PWM on PA3, at 90 degrees");

// -- 3. UI and touch -----------------------------------------------------------

UI.Initialize();
TouchBridge.Attach();

// The FT5xx6 on I2C5 reports panel pixels; its interrupt line is PB11
I2cController.Initialize(EPDomino24.I2c.I2c5);
using var gpio = new GpioController(new EPDomino24.Gpio.Driver());
using var touch = new FT5xx6Controller(EPDomino24.I2c.I2c5, EPDomino24.Gpio.Pin.PB11, gpio);
touch.TouchDown += (_, e) => TouchBridge.Feed(e.X, e.Y, pressed: true);
touch.TouchMove += (_, e) => TouchBridge.Feed(e.X, e.Y, pressed: true);
touch.TouchUp += (_, e) => TouchBridge.Feed(e.X, e.Y, pressed: false);

// -- 4. The screen ---------------------------------------------------------------

// The dial artwork (Resources/gauge.png, 800x480), shipped next to the program
var screen = new Screen { BackgroundColor = 0x000000 };
var artwork = Image.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Resources", "gauge.png")));
screen.SetBackgroundImage(artwork);

// The needle and the lit arc are drawn by Dial (Dial.cs) into a picture of the
// top of the screen, shown with an Image widget over the same part of the artwork
var dial = new Dial(artwork, height: 340);
var dialImage = new GHIElectronics.Endpoint.UI.Image(screen) {
    X = 0, Y = 0, Width = dial.Width, Height = dial.Height,
};

// The angle, under the dial, in the arc's color at that angle
var angle = new Label(screen) {
    FontSize = 32,
    Color = 0xFFFFFF,
    TextAlignment = TextAlignment.Center,
    X = 0, Y = 336, Width = Width, Height = 40,
};

var slider = new Slider(screen) {
    X = 100, Y = 392, Width = Width - 200, Height = 24,
    Value = 50,
};

var left = new Label(screen) { Text = "0%", FontSize = 20, Color = 0xB0BEC5, X = 30, Y = 390, Width = 60, Height = 30 };
var right = new Label(screen) { Text = "100%", FontSize = 20, Color = 0xB0BEC5, X = Width - 90, Y = 390, Width = 70, Height = 30 };

var caption = new Label(screen) {
    Text = "Servo Controller",
    FontSize = 20,
    Color = 0x78909C,
    TextAlignment = TextAlignment.Center,
    X = 0, Y = 440, Width = Width, Height = 30,
};

// The servo goes to the slider's angle at once; the needle swings there like
// a real meter's, overshooting a little and settling
double target = 90, needle = 0, speed = 0;

void Show(int percent) {
    var degrees = (int)Math.Round(percent * 180 / 100.0);
    target = degrees;
    angle.Text = $"{degrees}°   ({percent}%)";
    angle.Color = dial.ColorAt(degrees);
    servo.DutyCycle = DutyCycleFor(degrees);
}

void DrawDial() {
    dial.Draw(needle);
    dialImage.SetSource(dial.Buffer, dial.Width, dial.Height);
}

// 50 frames a second while the needle moves; nothing is drawn when it rests
using var animation = new UiTimer(20, () => {
    if (Math.Abs(target - needle) < 0.05 && Math.Abs(speed) < 0.05) return;
    speed = speed * 0.72 + (target - needle) * 0.09;
    needle += speed;
    if (Math.Abs(target - needle) < 0.05 && Math.Abs(speed) < 0.05) { needle = target; speed = 0; }
    DrawDial();
});

slider.ValueChanged += (_, _) => Show(slider.Value);
Show(slider.Value);
DrawDial();   // the needle starts at 0 and swings up to the slider's angle

screen.Load();
Console.WriteLine("Running. Slide the bar to move the servo. Ctrl+C to stop.");
UI.Run();

// -- Done: release the servo's pin -------------------------------------------------

servo.Stop();
PwmController.UnInitialize(ServoPin);
I2cController.UnInitialize(EPDomino24.I2c.I2c5);
Console.WriteLine("ServoController done");

// The PWM duty cycle (0 to 1) that turns the servo to this angle
static double DutyCycleFor(int degrees) {
    var pulseMs = PulseAt0DegreesMs + (PulseAt180DegreesMs - PulseAt0DegreesMs) * degrees / 180.0;
    return pulseMs / PeriodMs;
}
