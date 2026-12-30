// The robot's face: a round 1.28-inch 240x240 screen with a GC9A01 chip, on
// SPI. It is a DisplayController like the board's own panel, so the rest of
// the program draws on it the same way (Screen.cs).
//
//   Screen   Domino24 (mikroBUS #1)
//   SCL      PE12   SPI4 clock
//   SDA      PE14   SPI4 data out
//   DC       PZ6    command or picture data
//   CS       PZ7    low while the screen is spoken to
//   RST      PA12   reset
//   VCC 3.3 V, GND

using System.Buffers.Binary;
using System.Device.Gpio;
using System.Device.Gpio.Drivers;
using System.Device.Spi;
using System.Runtime.InteropServices;
using GHIElectronics.Endpoint.Devices.Display;
using GHIElectronics.Endpoint.Pins;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace Chatbot;

internal sealed class Gc9a01 : DisplayController {
    public const int Size = 240;

    private const int DcPin = EPDomino24.Gpio.Pin.PZ6;
    private const int CsPin = EPDomino24.Gpio.Pin.PZ7;
    private const int ResetPin = EPDomino24.Gpio.Pin.PA12;
    private const int Bus = EPDomino24.Spi.Spi4;
    // One transfer. A picture is 115,200 bytes; the system's default of 4096
    // would mean 29 transfers. The first Initialize after boot sets it.
    private const int Transfer = 32768;

    // Bits of "memory access control" (0x36): how the picture lies on the glass
    public const byte MirrorY = 0x80, MirrorX = 0x40, Bgr = 0x08;
    /// <summary>As it sits in the robot's head: header pins at the top</summary>
    public const byte InHead = Bgr | MirrorY;
    /// <summary>More than the bus can do (about 30 MHz in fact): it takes its fastest</summary>
    public const int Fastest = 32_000_000;

    private readonly GpioController gpio;
    // Port Z opened directly: the driver in Pins 0.5.8 looks for "GPIOJ" instead
    // of "GPIOZ" and cannot open PZ pins. With a fixed library use gpio here too.
    private readonly GpioController portZ = new(new LibGpiodDriver(EPDomino24.Gpio.GetChipId(DcPin)));
    private static readonly int Dc = EPDomino24.Gpio.GetLineId(DcPin), Cs = EPDomino24.Gpio.GetLineId(CsPin);
    private readonly SpiDevice spi;
    private readonly byte orientation;
    private readonly byte[] swapped = new byte[Size * Size * 2];
    private bool enabled;

    /// <param name="gpio">The board's pins (stays the caller's)</param>
    /// <param name="orientation">MirrorX, MirrorY and Bgr, as the screen is mounted</param>
    /// <param name="clock">The fastest SPI clock to use, in Hz</param>
    public Gc9a01(GpioController gpio, byte orientation = InHead, int clock = Fastest) {
        this.gpio = gpio;
        this.orientation = orientation;
        EPM815.Spi.Initialize(Bus, Transfer);
        this.spi = SpiDevice.Create(new SpiConnectionSettings(Bus, 0) { Mode = SpiMode.Mode0, ClockFrequency = clock });
        this.portZ.OpenPin(Cs, PinMode.Output, PinValue.High);
        this.portZ.OpenPin(Dc, PinMode.Output, PinValue.High);
        gpio.OpenPin(ResetPin, PinMode.Output, PinValue.High);
    }

    public override int Width => Size;
    public override int Height => Size;
    public override bool IsEnabled => this.enabled;

    public override void Enable() {
        if (this.enabled) {
            return;
        }
        this.gpio.Write(ResetPin, PinValue.Low);
        Thread.Sleep(20);
        this.gpio.Write(ResetPin, PinValue.High);
        Thread.Sleep(150);

        // The chip maker's start-up values (voltages, timing, gamma), as in
        // the usual GC9A01 drivers; most of these registers are not documented
        this.Command(0xEF);
        this.Command(0xEB, 0x14);
        this.Command(0xFE);
        this.Command(0xEF);
        this.Command(0xEB, 0x14);
        this.Command(0x84, 0x40);
        this.Command(0x85, 0xFF);
        this.Command(0x86, 0xFF);
        this.Command(0x87, 0xFF);
        this.Command(0x88, 0x0A);
        this.Command(0x89, 0x21);
        this.Command(0x8A, 0x00);
        this.Command(0x8B, 0x80);
        this.Command(0x8C, 0x01);
        this.Command(0x8D, 0x01);
        this.Command(0x8E, 0xFF);
        this.Command(0x8F, 0xFF);
        this.Command(0xB6, 0x00, 0x00);
        this.Command(0x36, this.orientation);
        this.Command(0x3A, 0x05);                 // 16 bits a pixel, RGB565
        this.Command(0x90, 0x08, 0x08, 0x08, 0x08);
        this.Command(0xBD, 0x06);
        this.Command(0xBC, 0x00);
        this.Command(0xFF, 0x60, 0x01, 0x04);
        this.Command(0xC3, 0x13);
        this.Command(0xC4, 0x13);
        this.Command(0xC9, 0x22);
        this.Command(0xBE, 0x11);
        this.Command(0xE1, 0x10, 0x0E);
        this.Command(0xDF, 0x21, 0x0C, 0x02);
        this.Command(0xF0, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A);
        this.Command(0xF1, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F);
        this.Command(0xF2, 0x45, 0x09, 0x08, 0x08, 0x26, 0x2A);
        this.Command(0xF3, 0x43, 0x70, 0x72, 0x36, 0x37, 0x6F);
        this.Command(0xED, 0x1B, 0x0B);
        this.Command(0xAE, 0x77);
        this.Command(0xCD, 0x63);
        this.Command(0x70, 0x07, 0x07, 0x04, 0x0E, 0x0F, 0x09, 0x07, 0x08, 0x03);
        this.Command(0xE8, 0x34);
        this.Command(0x62, 0x18, 0x0D, 0x71, 0xED, 0x70, 0x70, 0x18, 0x0F, 0x71, 0xEF, 0x70, 0x70);
        this.Command(0x63, 0x18, 0x11, 0x71, 0xF1, 0x70, 0x70, 0x18, 0x13, 0x71, 0xF3, 0x70, 0x70);
        this.Command(0x64, 0x28, 0x29, 0xF1, 0x01, 0xF1, 0x00, 0x07);
        this.Command(0x66, 0x3C, 0x00, 0xCD, 0x67, 0x45, 0x45, 0x10, 0x00, 0x00, 0x00);
        this.Command(0x67, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x01, 0x54, 0x10, 0x32, 0x98);
        this.Command(0x74, 0x10, 0x85, 0x80, 0x00, 0x00, 0x4E, 0x00);
        this.Command(0x98, 0x3E, 0x07);
        this.Command(0x21);                       // this glass shows colors inverted without it
        this.Command(0x11);                       // wake up
        Thread.Sleep(120);

        this.enabled = true;
        this.Flush(new byte[Size * Size * 2]);    // black, before it is switched on: no snow
        this.Command(0x29);                       // on
        Thread.Sleep(20);
    }

    public override void Disable() {
        if (this.enabled) {
            this.Command(0x28);
            this.enabled = false;
        }
    }

    public override void Flush(ReadOnlySpan<byte> pixels, PixelFormat format, int x, int y, int width, int height) {
        if (format != PixelFormat.Format16bppRgb565) {
            throw new NotSupportedException("The round screen takes RGB565 pictures only");
        }
        if (x < 0 || y < 0 || width < 1 || height < 1 || x + width > Size || y + height > Size) {
            throw new ArgumentOutOfRangeException(nameof(width), $"{width}x{height} at {x},{y} is not inside {Size}x{Size}");
        }
        var length = width * height * 2;
        var data = this.swapped.AsSpan(0, length);
        // the screen wants the high byte of each pixel first
        BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, ushort>(pixels[..length]), MemoryMarshal.Cast<byte, ushort>(data));

        this.Command(0x2A, 0, (byte)x, 0, (byte)(x + width - 1));
        this.Command(0x2B, 0, (byte)y, 0, (byte)(y + height - 1));
        this.portZ.Write(Cs, PinValue.Low);
        this.portZ.Write(Dc, PinValue.Low);
        this.spi.WriteByte(0x2C);
        this.portZ.Write(Dc, PinValue.High);
        for (var at = 0; at < length; at += Transfer) {
            this.spi.Write(data.Slice(at, Math.Min(Transfer, length - at)));
        }
        this.portZ.Write(Cs, PinValue.High);
    }

    private void Command(byte command, params ReadOnlySpan<byte> values) {
        this.portZ.Write(Cs, PinValue.Low);
        this.portZ.Write(Dc, PinValue.Low);
        this.spi.WriteByte(command);
        this.portZ.Write(Dc, PinValue.High);
        if (values.Length > 0) {
            this.spi.Write(values);
        }
        this.portZ.Write(Cs, PinValue.High);
    }

    public override void Dispose() {
        this.spi.Dispose();
        this.portZ.Dispose();
        this.gpio.ClosePin(ResetPin);
    }
}
