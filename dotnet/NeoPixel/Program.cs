// NeoPixel: shows 0 to 9, then a to z, in red, one character at a time, on a
// WS2812 (NeoPixel) LED panel. The panel is a display: the text is drawn with
// the Drawing library and flushed to the LEDs, like on any other screen.
//
// Wiring: the panel's data input to PH10 on the EPM815, its 5 V and ground to
// a supply that can feed the LEDs. Columns and Rows are the panel's size: an
// 8 x 8 panel here, and a strip of 32 LEDs would be 32 x 1.
//
// F5 runs it on the board. Stop it with Shift+F5.

using System.Device.Gpio;
using GHIElectronics.Endpoint.Drawing;
using GHIElectronics.Endpoint.Drivers.Worldsemi.WS2812;
using GHIElectronics.Endpoint.Pins;

const int Columns = 8;
const int Rows = 8;
const string Characters = "0123456789abcdefghijklmnopqrstuvwxyz";

// Pixel5x7.ttf draws every character 5 pixels wide and 7 high (8 with the
// tails of g, j, p, q and y) at size 8, each pixel on exactly one LED
const int FontSize = 8;
const int CharacterWidth = 5;

var gpio = new GpioController(new EPM815.Gpio.Driver());
using var leds = new WS2812Controller(gpio.OpenPin(EPM815.Gpio.Pin.PH10), Columns, Rows);

// How the panel's LEDs are chained. On this 8 x 8 panel, held with its data
// wire at the bottom-left, LED 0 is the bottom-left pixel, the bottom row runs
// left to right, and each row above runs back the other way (zigzag). With no
// call, LED 0 is the top-left pixel and every row runs left to right.
leds.SetDataAccessControl(swapRowColumn: false, invertRow: true, invertColumn: false, useBgrPanel: false, zigzag: true);
leds.Brightness = 0.1;   // full brightness is very bright and draws a lot of current
leds.Enable();

using var font = Font.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Resources", "Pixel5x7.ttf")));
using var canvas = Canvas.Create(leds.Width, leds.Height, PixelFormat.Rgb565);
var x = (leds.Width - CharacterWidth) / 2;
var y = (leds.Height - FontSize) / 2;

while (true) {
    foreach (var character in Characters) {
        canvas.Clear(Color.Black);
        canvas.DrawText(character.ToString(), font, x, y, FontSize, Color.Red);
        leds.Flush(canvas.Buffer);
        Thread.Sleep(500);
    }
}
