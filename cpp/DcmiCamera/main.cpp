// DcmiCamera: a camera on the DCMI (the parallel camera interface), shown live
// on the display. Press F1 to save a photo (JPEG) in the "saved" folder.
//
// For EPM815 Dev with an OV9655 camera module on its DCMI header: the camera's
// I2C is I2C6, its reset is PA5 and its power-down PC13, and the board gives it
// its 16 MHz clock. Another camera needs its own driver from the Endpoint
// drivers (Ov9655.h here); the rest of the program stays the same.
//
// The display is the one set up for the board (its settings in the Endpoint
// extension). The camera's pictures are 640 x 480: a smaller display shows
// their centre.

#include <algorithm>
#include <chrono>
#include <condition_variable>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <mutex>
#include <stdexcept>
#include <string>
#include <thread>
#include <vector>

#include <endpoint.h>

#include "Ov9655.h"

using namespace GHIElectronics::Endpoint;
using namespace GHIElectronics::Endpoint::Devices::Camera;
using namespace GHIElectronics::Endpoint::Devices::Display;
using namespace GHIElectronics::Endpoint::Devices::Gpio;
using namespace GHIElectronics::Endpoint::Drivers::Omnivision::OV9655;

constexpr int ButtonF1 = Core::EPM815::Gpio::Pin::PH2;  // F1 on EPM815 Dev

int main() {
    // Print each line at once, also when the output goes to VS Code
    std::setvbuf(stdout, nullptr, _IOLBF, 0);

    Core::I2cController::Initialize(Core::EPM815::I2c::I2c6);
    GpioController gpio;

    DcmiController dcmi(Core::EPM815::Dcmi::Dcmi1);
    OV9655Controller camera(dcmi, Core::EPM815::I2c::I2c6, &gpio, Core::EPM815::Gpio::Pin::PA5,
                            Core::EPM815::Gpio::Pin::PC13);
    std::printf("Camera: %d x %d, %g pictures per second\n", dcmi.Width(), dcmi.Height(), camera.FrameRate());

    auto display = DisplayController::GetDefault();
    if (!display) {
        throw std::runtime_error("No display is set up for this board");
    }
    display->Enable();

    // The part of the picture that fits on the display, in the middle of both
    int width = std::min(dcmi.Width(), display->Width());
    int height = std::min(dcmi.Height(), display->Height());
    int fromX = (dcmi.Width() - width) / 2, fromY = (dcmi.Height() - height) / 2;
    int toX = (display->Width() - width) / 2, toY = (display->Height() - height) / 2;
    std::vector<uint8_t> shown(static_cast<size_t>(width) * height * 2);

    // The camera sends RGB565, what the display shows: only the rows are copied
    dcmi.FrameReceived += [&](DcmiController&, const DcmiFrameReceivedEventArgs& e) {
        for (int row = 0; row < height; row++) {
            std::memcpy(&shown[static_cast<size_t>(row) * width * 2],
                        e.Data().data() + (static_cast<size_t>(fromY + row) * e.Width() + fromX) * 2,
                        static_cast<size_t>(width) * 2);
        }
        display->Flush(shown.data(), shown.size(), PixelFormat::Format16bppRgb565, toX, toY, width, height);
    };
    dcmi.StartStreaming();

    // F1 saves a photo
    std::mutex lock;
    std::condition_variable wake;
    int presses = 0;
    gpio.OpenPin(ButtonF1, PinMode::InputPullUp);
    gpio.RegisterCallbackForPinValueChangedEvent(ButtonF1, PinEventTypes::Falling, [&](GpioController&, const PinValueChangedEventArgs&) {
        std::lock_guard<std::mutex> guard(lock);
        presses++;
        wake.notify_one();
    });
    std::filesystem::create_directories("saved");
    std::printf("Press F1 to save a photo\n");

    for (int photo = 1;; photo++) {
        {
            std::unique_lock<std::mutex> guard(lock);
            wake.wait(guard, [&] { return presses > 0; });
        }
        std::string path = "saved/photo" + std::to_string(photo) + ".jpg";
        dcmi.StopStreaming();
        dcmi.Output(DcmiOutput::Jpeg);
        dcmi.Capture(path);
        dcmi.Output(DcmiOutput::Raw);
        dcmi.StartStreaming();
        std::printf("Saved %s\n", path.c_str());
        std::this_thread::sleep_for(std::chrono::milliseconds(300));  // the button settles
        std::lock_guard<std::mutex> guard(lock);
        presses = 0;
    }
}
