// NeoPixel: shows 0 to 9, then a to z, in red, one character at a time, on a
// WS2812 (NeoPixel) LED panel. The panel is a display: the text is drawn with
// the Drawing library and flushed to the LEDs, like on any other screen.
//
// Wiring: the panel's data input to PH10 on the EPM815, its 5 V and ground to
// a supply that can feed the LEDs. Columns and Rows are the panel's size: an
// 8 x 8 panel here, and a strip of 32 LEDs would be 32 x 1.
//
// F5 runs it on the board. Stop it with Shift+F5.

#include <chrono>
#include <cstdio>
#include <fstream>
#include <iterator>
#include <string>
#include <thread>
#include <vector>

#include <endpoint.h>

#include "endpoint/drivers/Worldsemi/Ws2812.h"

using namespace GHIElectronics::Endpoint;
using namespace GHIElectronics::Endpoint::Devices::Gpio;
using namespace GHIElectronics::Endpoint::Drawing;
using namespace GHIElectronics::Endpoint::Drivers::Worldsemi::WS2812;

constexpr int Columns = 8;
constexpr int Rows = 8;
const std::string Characters = "0123456789abcdefghijklmnopqrstuvwxyz";

// Pixel5x7.ttf draws every character 5 pixels wide and 7 high (8 with the
// tails of g, j, p, q and y) at size 8, each pixel on exactly one LED
constexpr int FontSize = 8;
constexpr int CharacterWidth = 5;

// The Resources folder is deployed next to the program, which runs in its
// own folder
std::vector<uint8_t> ReadAllBytes(const std::string& path) {
    std::ifstream file(path, std::ios::binary);
    if (!file) {
        throw Core::IOException("Cannot open " + path);
    }
    return std::vector<uint8_t>(std::istreambuf_iterator<char>(file), {});
}

int main()
{
    // Print each line at once, also when the output goes to VS Code
    std::setvbuf(stdout, nullptr, _IOLBF, 0);

    GpioController gpio;
    WS2812Controller leds(gpio.OpenPin(Core::EPM815::Gpio::Pin::PH10), Columns, Rows);

    // How the panel's LEDs are chained. On this 8 x 8 panel, held with its data
    // wire at the bottom-left, LED 0 is the bottom-left pixel, the bottom row
    // runs left to right, and each row above runs back the other way (zigzag).
    // With no call, LED 0 is the top-left pixel and every row runs left to right.
    leds.SetDataAccessControl(/*swapRowColumn*/ false, /*invertRow*/ true, /*invertColumn*/ false,
                              /*useBgrPanel*/ false, /*zigzag*/ true);
    leds.SetBrightness(0.1);  // full brightness is very bright and draws a lot of current
    leds.Enable();

    auto font = Font::Load(ReadAllBytes("Resources/Pixel5x7.ttf"));
    auto canvas = Canvas::Create(leds.Width(), leds.Height(), Drawing::PixelFormat::Rgb565);
    int x = (leds.Width() - CharacterWidth) / 2;
    int y = (leds.Height() - FontSize) / 2;

    for (;;) {
        for (char character : Characters) {
            canvas.Clear(Color::Black());
            canvas.DrawText(std::string(1, character), font, x, y, FontSize, Color::Red());
            leds.Flush(canvas.Buffer().data(), canvas.Buffer().size());
            std::this_thread::sleep_for(std::chrono::milliseconds(500));
        }
    }
}
