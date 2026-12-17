// DcmiCamera: a camera on the DCMI (the parallel camera interface), shown live
// on the display. Press F1 to save a photo (JPEG) in the "saved" folder.
//
// For EPM815 Dev with an OV9655 camera module on its DCMI header: the camera's
// I2C is I2C6, its reset is PA5 and its power-down PC13, and the board gives it
// its 16 MHz clock. Another camera needs its own driver from the Endpoint
// drivers; the rest of the program stays the same.
//
// The display is the one set up for the board (its settings in the Endpoint
// extension). The camera's pictures are 640 x 480: a smaller display shows
// their centre.

using System.Device.Gpio;
using System.Drawing.Imaging;
using GHIElectronics.Endpoint.Core;
using GHIElectronics.Endpoint.Devices.Camera;
using GHIElectronics.Endpoint.Devices.Display;
using GHIElectronics.Endpoint.Drivers.Omnivision.OV9655;
using GHIElectronics.Endpoint.Pins;

const int ButtonF1 = EPM815.Gpio.Pin.PH2;  // F1 on EPM815 Dev

I2cController.Initialize(EPM815.I2c.I2c6);
using var gpio = new GpioController(new EPM815.Gpio.Driver());

using var dcmi = new DcmiController(EPM815.Dcmi.Dcmi1);
using var camera = new OV9655Controller(dcmi, EPM815.I2c.I2c6, gpio,
    resetPin: EPM815.Gpio.Pin.PA5, powerDownPin: EPM815.Gpio.Pin.PC13);
Console.WriteLine($"Camera: {dcmi.Width} x {dcmi.Height}, {camera.FrameRate} pictures per second");

using var display = DisplayController.GetDefault()
    ?? throw new InvalidOperationException("No display is set up for this board");
display.Enable();

// The part of the picture that fits on the display, in the middle of both
var width = Math.Min(dcmi.Width, display.Width);
var height = Math.Min(dcmi.Height, display.Height);
var fromX = (dcmi.Width - width) / 2;
var fromY = (dcmi.Height - height) / 2;
var toX = (display.Width - width) / 2;
var toY = (display.Height - height) / 2;
var shown = new byte[width * height * 2];

// The camera sends RGB565, what the display shows: only the rows are copied
dcmi.FrameReceived += (sender, e) => {
    for (var row = 0; row < height; row++) {
        Array.Copy(e.Data, ((fromY + row) * e.Width + fromX) * 2, shown, row * width * 2, width * 2);
    }
    display.Flush(shown, PixelFormat.Format16bppRgb565, toX, toY, width, height);
};
dcmi.StartStreaming();

// F1 saves a photo
using var pressed = new SemaphoreSlim(0);
gpio.OpenPin(ButtonF1, PinMode.InputPullUp);
gpio.RegisterCallbackForPinValueChangedEvent(ButtonF1, PinEventTypes.Falling, (sender, e) => pressed.Release());
Directory.CreateDirectory("saved");
Console.WriteLine("Press F1 to save a photo");

for (var photo = 1; ; photo++) {
    pressed.Wait();
    var path = $"saved/photo{photo}.jpg";
    dcmi.StopStreaming();
    dcmi.Output = DcmiOutput.Jpeg;
    dcmi.Capture(path);
    dcmi.Output = DcmiOutput.Raw;
    dcmi.StartStreaming();
    Console.WriteLine($"Saved {path}");
    Thread.Sleep(300);  // the button settles
    while (pressed.CurrentCount > 0) {
        pressed.Wait();
    }
}
