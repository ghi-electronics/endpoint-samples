# How to make your own character

The robot's face is a set of short videos. You make one picture and up to five videos with an AI service, run one script, and press F5. No drawing and no code.

![The five clips of the cartoon face: idle, idle2, smile, talk, thinking](example.png)

*From left to right: `idle`, `idle2`, `smile`, `talk`, `thinking`.*

## What you need

- A Windows PC
- ffmpeg, a free video tool. Install it once with: `winget install Gyan.FFmpeg`
- An AI service that makes pictures, and one that makes videos and lets you set **both the first and the last frame**. The prompts below were written for Gemini, but other services should understand them too. Many of these services cost money

**Use only pictures you have the right to use.** For a picture of a real person, get that person's permission first.

## Step 1: make the start picture

Every video starts and ends on this one picture. That is what lets the robot go from any video to any other without a jump, so take your time to get it right.

The robot has its own printed hair and body, so the screen shows only the face. The screen is round: only the square in the middle of the picture is kept, and the corners of that square are hidden.

**A new character.** Change the first sentence to what you like:

```text
A cheerful cartoon character with big brown eyes and dark hair, in the style of a modern 3D animated movie. A 16:9 extreme close-up of the face. The face fills the full height of the picture and is exactly in the center: the hairline is near the top edge, the eyes are about 40% of the way down, and the chin is about 90% of the way down, with a little space below it. The head is perfectly upright and level, looking straight into the camera. The hair does not cover the eyebrows, eyes or cheeks. No shoulders and no clothes in view. Plain black background. Soft, bright, even light, with clear contrast in the eyes, eyebrows and lips. Lips closed, with a calm, friendly expression and only a very slight hint of a smile. Sharp and high resolution. No text.
```

**From a picture you have.** Give the service your picture with this prompt:

```text
Edit this picture into a 16:9 extreme close-up of the same face. Keep the face and the hair color the same. The face fills the full height of the picture and is exactly in the center: the hairline is near the top edge, the eyes are about 40% of the way down, and the chin is about 90% of the way down, with a little space below it. The head is perfectly upright and level, looking straight into the camera. The hair does not cover the eyebrows, eyes or cheeks. No shoulders and no clothes in view. Plain black background. Soft, bright, even light, with clear contrast in the eyes, eyebrows and lips. Lips closed, with a calm, friendly expression and only a very slight hint of a smile. Sharp and high resolution. No text.
```

Save it as `start.png`.

## Step 2: make the videos

Make a folder for them inside `CharacterBuild`. Its name becomes the name of your character, for example `CharacterBuild/robot1`. Use only letters, digits, `-` and `_`.

For **every** video:

- 16:9
- `start.png` as the first frame **and** as the last frame
- exactly the file name below

| File | Length | When the robot shows it | Needed? |
|---|---|---|---|
| `idle.mp4` | 4 s | Waiting, now and then | yes |
| `talk.mp4` | 4 to 8 s, **with sound** | Speaking | yes |
| `idle2.mp4` | 4 to 8 s | Waiting, most of the time | no, but it looks better |
| `smile.mp4` | 4 s | Greeting | no |
| `thinking.mp4` | 4 s | Preparing a slow answer | no |

The sound of `talk.mp4` is never played. The script uses it to find the part where the mouth moves.

### idle.mp4

```text
Animate the face in this picture. Extreme close-up of the face only. The character looks straight into the camera with warm, attentive eyes and closed lips. Two quick, natural blinks. Halfway through, the eyebrows lift very slightly and the corners of the closed lips rise into a small, soft smile for about one second, then relax. The head stays completely still, in the same position, size and angle as in the first frame: no turning, no tilting, no nodding. The hair does not move. No hands, shoulders or clothes come into view. Static camera, no zoom, no pan, no cuts. Background and lighting unchanged. No subtitles, captions or text. In the last second, return to exactly the starting pose and expression.
```

### idle2.mp4

```text
Animate the face in this picture. Extreme close-up of the face only. The character is quiet and relaxed and looks straight into the camera the whole time, with soft, friendly eyes and closed lips. The expression does not change. Only very small signs of life: slight, natural movement around the eyes, and two soft blinks at uneven moments. The head stays completely still, in the same position, size and angle as in the first frame: no turning, no tilting, no nodding. The hair does not move. No hands, shoulders or clothes come into view. Static camera, no zoom, no pan, no cuts. Background and lighting unchanged. No subtitles, captions or text. In the last second, return to exactly the starting pose and expression.
```

### smile.mp4

```text
Animate the face in this picture. Extreme close-up of the face only. The character looks straight into the camera and gives a warm, happy smile, as when greeting a friend: the cheeks lift and the eyes smile too. The smile begins right away, is held for about two seconds, then slowly relaxes. The head stays completely still, in the same position, size and angle as in the first frame: no turning, no tilting, no nodding. The hair does not move. No hands, shoulders or clothes come into view. Static camera, no zoom, no pan, no cuts. Background and lighting unchanged. No subtitles, captions or text. In the last second, return to exactly the starting pose and expression.
```

### talk.mp4

```text
Animate the face in this picture. Extreme close-up of the face only. The character speaks to the camera in a friendly, lively way, as in a casual conversation, with clear, natural mouth movements: the lips open, close and round visibly, without exaggeration and without a broad smile. The jaw moves naturally and the whole chin stays inside the picture. The eyes stay on the camera, with one or two natural blinks. Speaking starts right away and continues without long pauses until near the end, then the lips close. The head stays completely still, in the same position, size and angle as in the first frame: no turning, no tilting, no nodding. The hair does not move. No hands, shoulders or clothes come into view. Static camera, no zoom, no pan, no cuts. Background and lighting unchanged. No subtitles, captions or text. In the last second, return to exactly the starting pose and expression.
```

### thinking.mp4

```text
Animate the face in this picture. Extreme close-up of the face only. The character is thinking about an answer. Within the first half second, the eyes move up and to one side, the eyebrows draw together very slightly and the closed lips press together gently. The eyes stay there, with small natural movements, until about the third second, then return to the camera. Only the eyes, eyebrows and lips move. The head stays completely still, in the same position, size and angle as in the first frame: no turning, no tilting, no nodding. The hair does not move. No hands, shoulders or clothes come into view. Static camera, no zoom, no pan, no cuts. Background and lighting unchanged. No subtitles, captions or text. In the last second, return to exactly the starting pose and expression.
```

## Step 3: check the videos

The face fills the whole screen, so a small mistake is easy to see. Make a video again if:

- the head moves, turns or changes size
- the first and the last moment look different
- the chin leaves the picture in `talk.mp4`
- the mouth opens in `idle`, `idle2` or `thinking`
- the camera moves, or text appears

It is normal to need a few tries.

## Step 4: run the script

Open a terminal in the `CharacterBuild` folder and run it with the name of your folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\make-character.ps1 robot1
```

It cuts out the middle of each video, makes it 240 x 240 and writes the result to `Characters/robot1`. Your videos are not changed.

If it says that ffmpeg is not found, install it (see above) and open a new terminal.

## Step 5: show it on the robot

In `Settings.cs`, set the name of your character:

```csharp
public const string Character = "robot1";
```

Press **F5**. That is all.

If you leave `mycharacter` in the `Characters` folder, the robot has both, and you can ask it to switch. To carry only yours, delete `Characters/mycharacter` and the `bin` folder before you press F5.

## Optional: its own voice and manner

Create `Prompts/Characters/robot1.md`, with the same name as your character:

```text
---
voice: cedar
---
You are a calm, funny old sailor. You like short stories about the sea.
```

`voice` is one of the voices of the OpenAI Realtime API. The way of speaking comes from `voiceStyle` in `chatbot.json` on the ENDPOINT drive. It describes a cheerful young woman, so change it too if that does not fit your character.
