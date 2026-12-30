# RobotChatbot

A desk robot you can talk to, written in C# for **Endpoint Domino24**. It has an animated face on a round 1.28-inch screen, talks through the OpenAI Realtime API, remembers what you ask it to, and keeps a daily schedule. The files to 3D print its body are in `3D files`.

![The robot's body](3D%20files/robot.png)

## What you need

- Endpoint Domino24 with firmware 0.5.8 or later, on an SD card
- Round 1.28" 240 x 240 screen with a GC9A01 chip (SPI)
- Audio board: **ES7210 ES8311 NS4150B AEC CODEC Audio Module** (search for this name). It has the microphones and the speaker amplifier
- Small speaker, about 25 x 35 x 6 mm, if the audio board comes without one
- USB WiFi adapter, or USB Ethernet adapter
- 5 V, 2-3 A power supply. A PC's USB port can be too weak when the robot speaks loudly
- Your own [OpenAI API key](https://platform.openai.com/api-keys). OpenAI charges for its use
- Visual Studio or VS Code with the Endpoint extension

## Wiring

| Screen | Domino24 | | Audio board | Domino24 |
|---|---|---|---|---|
| VCC | 3.3 V | | VCC | 5 V |
| GND | GND | | GND | GND |
| SCL | PE12 | | MCK (MCLK) | PE0 |
| SDA | PE14 | | BCK (BCLK) | PD13 |
| DC | PZ6 | | WS (LRCK) | PD12 |
| CS | PZ7 | | DI (sound to the speaker) | PD11 (output of the Domino24) |
| RST | PA12 | | DO (sound from the microphones) | PF11 (input of the Domino24) |
| | | | SCL / SDA (I2C) | PB6 / PF15 |
| | | | EN (amplifier enable) | PC3 |

## Set up

Turn the board off, put its SD card in a PC and open the drive named **ENDPOINT**.

**1. WiFi.** Open `network.json`. In the `wifi` section change these three values and leave the rest as it is:

```json
"enableAtBoot": true,
"ssid": "your network",
"password": "your password",
```

For a USB Ethernet adapter, set `enableAtBoot` to `true` in the `ethernet` section instead. With the board connected over USB you can also do this in Endpoint Config: **Configuration > Network**.

**2. OpenAI key.** Create a text file named `openaikey.txt` on the same drive, with only your key in it. Never put the key in the source code or commit it.

**3.** Put the SD card back, plug in the WiFi adapter and turn the board on.

## Run

Open `RobotChatbot.slnx`, connect the board over USB and press **F5**. The LED is on while the robot connects. When it goes off, the robot greets you and listens: wait until it has finished speaking, then talk.

To start it whenever the board gets power, use Endpoint Config: **Application > Enable run at boot**.

While it runs, the sound from the microphone is sent to OpenAI.

## Make it yours

- **How it behaves:** edit `Prompts/default_rule.md` (language and greeting), then press F5. You can add more `.md` files: rules in `Prompts`, facts it should know in `Prompts/Knowledge`.
- **Settings:** `chatbot.json` on the ENDPOINT drive, written at the first start: volume, voice, model, time zone and more. `Settings.cs` explains each one.
- **Memory:** schedules, conversations and things to remember are text files in `/data/assistant` on the board.
- **Face:** make your own character from a picture and a few short AI videos. [How to make your own character](CharacterBuild/how-to-make-your-own-character.md) has every step, the prompts and the script.

## 3D files

One STL file for each part, in millimeters, already turned the way it should lie on the plate. They open in any slicer. Print one of each.

| File | Color | Support |
|---|---|---|
| `base_box`, `base_lid` | white | no |
| `arm_left_front`, `arm_left_back`, `arm_right_front`, `arm_right_back` | white | no |
| `legs`, `neck_lock` | white | no |
| `headphone_band` | white | no, 4 mm brim |
| `torso` | white | yes, only in the lowest 11 mm; 4 mm brim |
| `back_panel` | white | yes, only in the lowest 9 mm; 4 mm brim |
| `head`, `screen_clamp` | white | yes |
| `hair_front`, `hair_back` | black | yes |
| `ear_cup_left`, `ear_cup_right`, `flower` | pink | no |

Settings used: PLA, 0.24 mm layers, 3 walls, 15% infill, tree supports from the build plate only. The largest part is 108 x 81 mm and the tallest 84 mm.

You also need 11 M3x8 screws, 6 M3x12 screws and 17 M3 nuts (nylon), plus glue for the arms and the flower.

**Assembly**

1. **Arms:** glue the two halves of each arm together. Short pieces of 1.75 mm filament in the three holes line them up.
2. **Legs:** screw them onto the base lid from inside the lid (4 M3x8).
3. **Torso:** set it on the hips and fasten it from above, through the neck (1 M3x8).
4. **Wires:** run the speaker wire up one leg, and the screen wires up the other leg to the neck.
5. **Back:** push the arms into the shoulders, fix the speaker inside the back panel with double-sided tape, and close the panel (2 M3x12). Its screws also hold the arms.
6. **Head:** put the screen in from behind and clamp it (2 M3x8). Set the head on the neck and slide in the neck lock.
7. **Base:** screw the Domino24 into the box (4 M3x8), tape the audio board under the lid with the microphone below its opening, and close the lid (4 M3x12).
8. **Hair and headphones:** snap the hair on, add the band, press on the ear cups and glue on the flower.

This is a free hobby design. It has not been tested for strength, heat or safety and it is not a toy for children. Have someone qualified check it before you rely on it or sell it.
