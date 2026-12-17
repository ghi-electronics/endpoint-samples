# DcmiCamera: a camera on the DCMI (the parallel camera interface), shown live
# on the display. Press F1 to save a photo (JPEG) in the "saved" folder.
#
# For EPM815 Dev with an OV9655 camera module on its DCMI header: the camera's
# I2C is I2C6, its reset is PA5 and its power-down PC13, and the board gives it
# its 16 MHz clock. Another camera needs its own driver from the Endpoint
# drivers; the rest of the program stays the same.
#
# The display is the one set up for the board (its settings in the Endpoint
# extension). The camera's pictures are 640 x 480: a smaller display shows
# their centre.

import os
import threading
import time

from GHIElectronics.Endpoint.Core import I2cController
from GHIElectronics.Endpoint.Pins import EPM815
from GHIElectronics.Endpoint.Devices.Gpio import GpioController, PinEventTypes, PinMode
from GHIElectronics.Endpoint.Devices.Camera import DcmiController, DcmiOutput
from GHIElectronics.Endpoint.Devices.Display import DisplayController, PixelFormat
from GHIElectronics.Endpoint.Drivers.Omnivision.OV9655 import OV9655Controller

BUTTON_F1 = EPM815.Gpio.Pin.PH2  # F1 on EPM815 Dev

I2cController.Initialize(EPM815.I2c.I2c6)
gpio = GpioController()

dcmi = DcmiController(EPM815.Dcmi.Dcmi1)
camera = OV9655Controller(dcmi, EPM815.I2c.I2c6, gpio,
                          resetPin=EPM815.Gpio.Pin.PA5, powerDownPin=EPM815.Gpio.Pin.PC13)
print(f"Camera: {dcmi.Width} x {dcmi.Height}, {camera.FrameRate:g} pictures per second")

display = DisplayController.GetDefault()
if display is None:
    raise RuntimeError("No display is set up for this board")
display.Enable()

# The part of the picture that fits on the display, in the middle of both
width = min(dcmi.Width, display.Width)
height = min(dcmi.Height, display.Height)
from_x = (dcmi.Width - width) // 2
from_y = (dcmi.Height - height) // 2
to_x = (display.Width - width) // 2
to_y = (display.Height - height) // 2
shown = bytearray(width * height * 2)


# The camera sends RGB565, what the display shows: only the rows are copied
def show(sender, e):
    for row in range(height):
        start = ((from_y + row) * e.Width + from_x) * 2
        shown[row * width * 2:(row + 1) * width * 2] = e.Data[start:start + width * 2]
    display.Flush(shown, PixelFormat.Format16bppRgb565, to_x, to_y, width, height)


dcmi.FrameReceived += show
dcmi.StartStreaming()

# F1 saves a photo
pressed = threading.Semaphore(0)
gpio.OpenPin(BUTTON_F1, PinMode.InputPullUp)
gpio.RegisterCallbackForPinValueChangedEvent(BUTTON_F1, PinEventTypes.Falling, lambda sender, e: pressed.release())
os.makedirs("saved", exist_ok=True)
print("Press F1 to save a photo")

photo = 0
while True:
    pressed.acquire()
    photo += 1
    path = f"saved/photo{photo}.jpg"
    dcmi.StopStreaming()
    dcmi.Output = DcmiOutput.Jpeg
    dcmi.Capture(path)
    dcmi.Output = DcmiOutput.Raw
    dcmi.StartStreaming()
    print(f"Saved {path}")
    time.sleep(0.3)  # the button settles
    while pressed.acquire(blocking=False):
        pass
