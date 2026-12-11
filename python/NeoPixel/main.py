# NeoPixel: shows 0 to 9, then a to z, in red, one character at a time, on a
# WS2812 (NeoPixel) LED panel. The panel is a display: the text is drawn with
# the Drawing library and flushed to the LEDs, like on any other screen.
#
# Wiring: the panel's data input to PH10 on the EPM815, its 5 V and ground to
# a supply that can feed the LEDs. COLUMNS and ROWS are the panel's size: an
# 8 x 8 panel here, and a strip of 32 LEDs would be 32 x 1.
#
# F5 runs it on the board. Stop it with Shift+F5.

import os
import time

from GHIElectronics.Endpoint.Pins import EPM815
from GHIElectronics.Endpoint.Devices.Gpio import GpioController
from GHIElectronics.Endpoint.Drawing import Canvas, Color, Font, PixelFormat
from GHIElectronics.Endpoint.Drivers.Worldsemi.WS2812 import WS2812Controller

COLUMNS = 8
ROWS = 8
CHARACTERS = "0123456789abcdefghijklmnopqrstuvwxyz"

# Pixel5x7.ttf draws every character 5 pixels wide and 7 high (8 with the
# tails of g, j, p, q and y) at size 8, each pixel on exactly one LED
FONT_SIZE = 8
CHARACTER_WIDTH = 5

gpio = GpioController()
leds = WS2812Controller(gpio.OpenPin(EPM815.Gpio.Pin.PH10), COLUMNS, ROWS)

# How the panel's LEDs are chained. On this 8 x 8 panel, held with its data
# wire at the bottom-left, LED 0 is the bottom-left pixel, the bottom row runs
# left to right, and each row above runs back the other way (zigzag). With no
# call, LED 0 is the top-left pixel and every row runs left to right.
leds.SetDataAccessControl(swapRowColumn=False, invertRow=True, invertColumn=False, useBgrPanel=False, zigzag=True)
leds.Brightness = 0.1  # full brightness is very bright and draws a lot of current
leds.Enable()

here = os.path.dirname(os.path.abspath(__file__))
with open(os.path.join(here, "Resources", "Pixel5x7.ttf"), "rb") as f:
    font = Font.Load(f.read())
canvas = Canvas.Create(leds.Width, leds.Height, PixelFormat.Rgb565)
x = (leds.Width - CHARACTER_WIDTH) // 2
y = (leds.Height - FONT_SIZE) // 2

while True:
    for character in CHARACTERS:
        canvas.Clear(Color.Black)
        canvas.DrawText(character, font, x, y, FONT_SIZE, Color.Red)
        leds.Flush(canvas.Buffer)
        time.sleep(0.5)
