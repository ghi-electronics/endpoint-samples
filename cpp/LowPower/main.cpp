// LowPower: the two low-power modes of the board, with the API of TinyCLR OS.
//
// Sleep: the board pauses with everything kept, until button F1 is pressed or
// 60 seconds pass. Then the program goes on from where it was.
//
// Shutdown: the board powers off until PA0 is connected to GND or 2 minutes
// pass. Then it starts again from the beginning, as after power on, and
// Power::GetResetSource tells what woke it. The RESET button always wakes it too.
//
// The RTC wakes the board after those times. As with TinyCLR, the program sets
// the RTC up first: it sets the time only when the RTC is not valid yet. Once
// set, the RTC keeps counting, also while the board sleeps or is off.
//
// EP-Domino24 keeps the RTC running on a supercapacitor while its power is
// disconnected. Charging it is off after the power is cut, so the program
// turns it on at every start. Never turn charging on for a battery that is
// not rechargeable (such as a CR2032 coin cell): it can leak or explode.
//
// The LED shows each step: it blinks slowly for 10 seconds before Sleep and
// before Shutdown, it is off while the board sleeps or is off, and it blinks
// fast for 5 seconds after Shutdown wakes the board.
//
// For EP-Domino24. On another EPM815 board, use EPM815::Gpio::Pin and
// EPM815::WakeupPin with that board's pins.
//
// The board's USB connection to the PC stops while the board sleeps or is
// off, and debugging stops with it. Start this program with Ctrl+F5: it runs
// without the debugger and is set to start at boot, so it runs again after
// Shutdown and shows what woke the board. The "endpoint: stop run at boot"
// task undoes that.

#include <chrono>
#include <cstdio>
#include <thread>

#include <endpoint.h>

using namespace GHIElectronics::Endpoint::Core;
using namespace GHIElectronics::Endpoint::Devices::Gpio;
using namespace GHIElectronics::Endpoint::Devices::Rtc;
using namespace GHIElectronics::Endpoint::Native;
using namespace std::chrono;

constexpr int Led = EPDomino24::Gpio::Led;

static const char* Name(ResetSource source) {
    switch (source) {
        case ResetSource::PowerOn: return "PowerOn";
        case ResetSource::ResetPin: return "ResetPin";
        case ResetSource::BrownoutReset: return "BrownoutReset";
        case ResetSource::SystemReset: return "SystemReset";
        case ResetSource::WatchdogReset: return "WatchdogReset";
        case ResetSource::LowPowerRtc: return "LowPowerRtc";
        case ResetSource::LowPowerWakeupPin: return "LowPowerWakeupPin";
        default: return "Other";
    }
}

// Blinks the LED for the given time, then leaves it off
static void Blink(GpioController& gpio, seconds time, milliseconds period) {
    for (auto end = steady_clock::now() + time; steady_clock::now() < end;) {
        gpio.Write(Led, PinValue::High);
        std::this_thread::sleep_for(period / 2);
        gpio.Write(Led, PinValue::Low);
        std::this_thread::sleep_for(period / 2);
    }
}

int main() {
    // Print each line at once, also when the output goes to VS Code
    std::setvbuf(stdout, nullptr, _IOLBF, 0);

    GpioController gpio;
    gpio.OpenPin(Led, PinMode::Output, PinValue::High);

    auto source = Power::GetResetSource();
    std::printf("Started by: %s\n", Name(source));

    // The RTC: set it only when its time is not valid yet
    RtcController rtc;
    if (!rtc.IsValid()) {
        rtc.DateTime(sys_days{year{2026} / January / 1});   // the real time, for example from the network
    }
    rtc.SetChargeMode(BatteryChargeMode::Fast);   // the board's supercapacitor; only for a supercapacitor or rechargeable battery

    // Woken from the Shutdown below: blink fast, then done, rather than shut
    // down again at every boot
    if (source == ResetSource::LowPowerRtc || source == ResetSource::LowPowerWakeupPin) {
        Blink(gpio, seconds(5), milliseconds(200));
        gpio.Write(Led, PinValue::High);
        return 0;
    }

    // A pin with a callback wakes the board from Sleep
    gpio.OpenPin(EPDomino24::ButtonF1, PinMode::InputPullUp);
    gpio.RegisterCallbackForPinValueChangedEvent(EPDomino24::ButtonF1, PinEventTypes::Falling,
                                                 [](GpioController&, const PinValueChangedEventArgs&) {
                                                     std::printf("F1 pressed\n");
                                                 });

    std::printf("Sleep in 10 seconds\n");
    Blink(gpio, seconds(10), milliseconds(1000));

    std::printf("Sleep: press F1, or wait 60 seconds\n");
    auto asleep = system_clock::now();
    Power::Sleep(system_clock::now() + seconds(60));
    std::printf("Awake after %.1f seconds\n", duration<double>(system_clock::now() - asleep).count());

    std::printf("Shutdown in 10 seconds\n");
    Blink(gpio, seconds(10), milliseconds(1000));

    std::printf("Shutdown: connect PA0 to GND, or wait 2 minutes\n");
    Power::WakeupEdge = WakeupEdge::Falling;
    Power::Shutdown(EPDomino24::WakeupPin::PA0, system_clock::now() + minutes(2));
}
