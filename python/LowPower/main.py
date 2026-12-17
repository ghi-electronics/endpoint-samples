# LowPower: the two low-power modes of the board, with the API of TinyCLR OS.
#
# Sleep: the board pauses with everything kept, until button F1 is pressed or
# 60 seconds pass. Then the program goes on from where it was.
#
# Shutdown: the board powers off until PA0 is connected to GND or 2 minutes
# pass. Then it starts again from the beginning, as after power on, and
# Power.GetResetSource tells what woke it. The RESET button always wakes it too.
#
# The RTC wakes the board after those times. As with TinyCLR, the program sets
# the RTC up first: it sets the time only when the RTC is not valid yet. Once
# set, the RTC keeps counting, also while the board sleeps or is off.
#
# EP-Domino24 keeps the RTC running on a supercapacitor while its power is
# disconnected. Charging it is off after the power is cut, so the program
# turns it on at every start. Never turn charging on for a battery that is
# not rechargeable (such as a CR2032 coin cell): it can leak or explode.
#
# The LED shows each step: it blinks slowly for 10 seconds before Sleep and
# before Shutdown, it is off while the board sleeps or is off, and it blinks
# fast for 5 seconds after Shutdown wakes the board.
#
# For EP-Domino24. On another EPM815 board, use EPM815.Gpio.Pin and
# EPM815.WakeupPin with that board's pins.
#
# The board's USB connection to the PC stops while the board sleeps or is
# off, and debugging stops with it. Start this program with Ctrl+F5: it runs
# without the debugger and is set to start at boot, so it runs again after
# Shutdown and shows what woke the board. The "endpoint: stop run at boot"
# task undoes that.

import sys
import time
from datetime import datetime, timedelta, timezone

from GHIElectronics.Endpoint.Pins import EPDomino24
from GHIElectronics.Endpoint.Devices.Gpio import GpioController, PinEventTypes, PinMode, PinValue
from GHIElectronics.Endpoint.Devices.Rtc import BatteryChargeMode, RtcController
from GHIElectronics.Endpoint.Native import Power, ResetSource, WakeupEdge

LED = EPDomino24.Gpio.Led

gpio = GpioController()
gpio.OpenPin(LED, PinMode.Output, PinValue.High)


def blink(seconds, period):
    """Blinks the LED for the given time, then leaves it off"""
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        gpio.Write(LED, PinValue.High)
        time.sleep(period / 2)
        gpio.Write(LED, PinValue.Low)
        time.sleep(period / 2)


source = Power.GetResetSource()
print(f"Started by: {source.name}")

# The RTC: set it only when its time is not valid yet
rtc = RtcController()
if not rtc.IsValid:
    rtc.DateTime = datetime(2026, 1, 1, tzinfo=timezone.utc)   # the real time, for example from the network
rtc.SetChargeMode(BatteryChargeMode.Fast)   # the board's supercapacitor; only for a supercapacitor or rechargeable battery

# Woken from the Shutdown below: blink fast, then done, rather than shut down
# again at every boot
if source in (ResetSource.LowPowerRtc, ResetSource.LowPowerWakeupPin):
    blink(5, 0.2)
    gpio.Write(LED, PinValue.High)
    sys.exit()

# A pin with a callback wakes the board from Sleep
gpio.OpenPin(EPDomino24.ButtonF1, PinMode.InputPullUp)
gpio.RegisterCallbackForPinValueChangedEvent(EPDomino24.ButtonF1, PinEventTypes.Falling,
                                             lambda sender, e: print("F1 pressed"))

print("Sleep in 10 seconds")
blink(10, 1)

print("Sleep: press F1, or wait 60 seconds")
asleep = datetime.now()
Power.Sleep(datetime.now() + timedelta(seconds=60))
print(f"Awake after {(datetime.now() - asleep).total_seconds():.1f} seconds")

print("Shutdown in 10 seconds")
blink(10, 1)

print("Shutdown: connect PA0 to GND, or wait 2 minutes")
Power.WakeupEdge = WakeupEdge.Falling
Power.Shutdown(EPDomino24.WakeupPin.PA0, datetime.now() + timedelta(minutes=2))
