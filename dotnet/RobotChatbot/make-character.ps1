# Turns a folder of videos into the face on the robot's round screen.
#
#   powershell -ExecutionPolicy Bypass -File make-character.ps1 <videos folder> [-Fps 24] [-Name name]
#
# Videos: idle.mp4 and talk.mp4 are needed; idle2, smile and thinking
# are optional. Every video should start and end on the same
# pose. The result goes to Characters\<name> next to this script: each folder
# there is one assistant to switch between. The program carries them all, so the
# next F5 puts the new character on the board.
# Needs ffmpeg.
#
# Optional about.txt in the videos folder: the first line is the assistant's name,
# the lines after it say how it behaves.
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Videos,
    [ValidateRange(8, 30)][int]$Fps = 24,
    [string]$Name
)
$ErrorActionPreference = 'Stop'
$size = 240       # the round screen: the square in the middle of the video is kept
$thumb = 48       # the small copies (Face/Previews.cs has the same number)
$required = 'idle', 'talk'
$optional = 'idle2', 'smile', 'thinking'

function Find-Program([string]$file, [string]$root, [string]$what) {
    $onPath = Get-Command $file -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $found = Get-ChildItem -Path $root -Filter $file -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.FullName }
    throw "$file not found: $what"
}

# Where somebody speaks in a video, from its sound: (first, last) second, or $null
function Find-Speech([string]$ffmpeg, [string]$video, [double]$length) {
    $log = [IO.Path]::GetTempFileName()
    try {
        $arguments = "-hide_banner -nostats -i `"$video`" -vn -af silencedetect=noise=-30dB:d=0.15 -f null -"
        Start-Process -FilePath $ffmpeg -ArgumentList $arguments -NoNewWindow -Wait -RedirectStandardError $log
        $text = Get-Content -Path $log -Raw
        if ($text -notmatch 'Audio:') { return $null }
        $invariant = [Globalization.CultureInfo]::InvariantCulture
        $starts = @([regex]::Matches($text, 'silence_start: (-?[\d.]+)') | ForEach-Object { [double]::Parse($_.Groups[1].Value, $invariant) })
        $ends = @([regex]::Matches($text, 'silence_end: (-?[\d.]+)') | ForEach-Object { [double]::Parse($_.Groups[1].Value, $invariant) })
        # the sounds are what lies between the silences; very short ones are clicks
        $sounds = @()
        $from = 0.0
        for ($i = 0; $i -lt $starts.Count; $i++) {
            if ($starts[$i] - $from -ge 0.25) { $sounds += , @($from, $starts[$i]) }
            $from = if ($i -lt $ends.Count) { $ends[$i] } else { $length }
        }
        if ($length - $from -ge 0.25) { $sounds += , @($from, $length) }
        if ($sounds.Count -eq 0) { return $null }
        return @($sounds[0][0], $sounds[$sounds.Count - 1][1])
    }
    finally {
        Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    }
}

$Videos = (Resolve-Path -LiteralPath $Videos).Path.TrimEnd('\')
if (-not $Name) { $Name = Split-Path -Leaf $Videos }
foreach ($clip in $required) {
    if (-not (Test-Path -LiteralPath "$Videos\$clip.mp4")) { throw "$Videos has no $clip.mp4" }
}
$ffmpeg = Find-Program 'ffmpeg.exe' "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" 'install it with: winget install Gyan.FFmpeg'

$output = Join-Path $PSScriptRoot "Characters\$Name"
$settingsFile = Join-Path $output 'character.json'
New-Item -ItemType Directory -Force $output | Out-Null

$talk = 0
foreach ($clip in ($required + $optional)) {
    $video = "$Videos\$clip.mp4"
    $target = Join-Path $output "$clip.mjpeg"
    if (-not (Test-Path -LiteralPath $video)) {
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
        if (Test-Path -LiteralPath "$output\$clip.thumb") { Remove-Item -LiteralPath "$output\$clip.thumb" }
        continue
    }
    $filter = "fps=$Fps,scale=${size}:${size}:force_original_aspect_ratio=increase:flags=lanczos,crop=${size}:${size}"
    & $ffmpeg -v error -y -i $video -an -vf $filter -c:v mjpeg -q:v 3 -pix_fmt yuvj420p -f mjpeg $target
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not convert $video" }
    # small gray copies: the chatbot switches clips where her head is in the same place
    & $ffmpeg -v error -y -f mjpeg -i $target -vf "scale=${thumb}:${thumb}:flags=area" -pix_fmt gray -f rawvideo "$output\$clip.thumb"
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not make the previews of $video" }
    # count the pictures: each one starts with the bytes FF D8 FF
    $bytes = [IO.File]::ReadAllBytes($target)
    $latin = [Text.Encoding]::GetEncoding(28591).GetString($bytes)
    $frames = [regex]::Matches($latin, "$([char]0xFF)$([char]0xD8)$([char]0xFF)").Count
    '{0,-10} {1,4} pictures, {2,5:N1} MB' -f $clip, $frames, ($bytes.Length / 1MB)
    if ($clip -eq 'talk') { $talk = $frames }
}

# The part of talk.mp4 in which she speaks: that is what plays while the chatbot talks
$speech = Find-Speech $ffmpeg "$Videos\talk.mp4" ($talk / $Fps)
if ($speech) {
    $talkFrom = [Math]::Max(0, [int][Math]::Floor($speech[0] * $Fps))
    $talkTo = [Math]::Min($talk - 1, [int][Math]::Ceiling($speech[1] * $Fps))
}
if (-not $speech -or $talkTo - $talkFrom -lt $Fps / 2) {
    $talkFrom = [int]($talk * 0.1)
    $talkTo = [int]($talk * 0.9)
    'talk: no clear speech in its sound, using the middle of the video'
}
'talk: pictures {0} to {1} are played while she speaks' -f $talkFrom, $talkTo

$character = [ordered]@{ name = $Name; width = $size; height = $size; fps = $Fps; talkFrom = $talkFrom; talkTo = $talkTo }
if (Test-Path -LiteralPath "$Videos\about.txt") {
    $lines = @(Get-Content -LiteralPath "$Videos\about.txt" -Encoding UTF8 | Where-Object { $_.Trim() })
    if ($lines.Count -gt 0) { $character.title = [string]$lines[0].Trim() }
    if ($lines.Count -gt 1) { $character.about = [string](($lines[1..($lines.Count - 1)] | ForEach-Object { $_.Trim() }) -join ' ') }
    "about.txt: name '$($character.title)'"
}
[IO.File]::WriteAllText($settingsFile, ($character | ConvertTo-Json -Compress))
"Wrote $output"
'Press F5 to put it on the board'
