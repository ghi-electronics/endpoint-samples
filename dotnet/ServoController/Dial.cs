// Dial - draws the gauge's moving parts over the artwork, into a Canvas:
//
//   - the artwork's colored arc is lit up to the needle and dimmed past it,
//     like the lights of a car's rev counter
//   - a tapered needle with a hot core and a red glow
//   - the artwork's chrome hub back on top, so the needle turns under it
//
// The finished picture (Buffer) is shown with a UI Image widget. Only the
// top part of the screen, where the needle and the arc are, is redrawn, and
// each frame touches only the pixels that can change, so the needle moves
// smoothly even in a Debug build.

using GHIElectronics.Endpoint.Drawing;

using Image = GHIElectronics.Endpoint.Drawing.Image;

sealed class Dial {
    // The artwork's dial, measured on the 800x480 picture: the hub's centre,
    // and the colored arc, a half circle flattened to 0.843 of its width
    const double PivotX = 397.5, PivotY = 297.5;
    const double Flattening = 0.843;
    const double ArcRadius = 318;
    const double HubRadius = 19.5;

    // Past the needle the arc keeps this much of its brightness, and it fades
    // from lit to dim over this many degrees
    const double UnlitBrightness = 0.2;
    const double FadeDegrees = 2.5;

    // The needle, in pixels: its tip reaches the arc; it is widest at the hub
    const double NeedleReach = 290;
    const double TailLength = 26;
    const double HubHalfWidth = 10, TipHalfWidth = 1.6, TailHalfWidth = 6;
    const double GlowWidth = 12, GlowStrength = 0.55;

    readonly Canvas canvas;
    readonly byte[] pixels;     // the canvas's RGB565 pixels, two bytes each
    readonly int width, height;

    // The artwork with the arc lit up to arcShownAt; the needle is drawn over
    // a copy of it
    readonly byte[] arcLayer;
    double arcShownAt = -90;

    // The arc's pixels, sorted by their angle on the dial
    readonly int[] arcPixel;
    readonly float[] arcDegrees;
    readonly float[] arcWeight;    // how much of the pixel is arc (0 to 1)
    readonly uint[] arcColor;      // its color in the artwork, 0xRRGGBB
    readonly ushort[] arcLit, arcUnlit;

    // The hub's pixels, put back after the needle is drawn
    readonly int[] hubPixel;
    readonly ushort[] hubColor;

    // The arc's color at each whole degree, for the angle readout
    readonly uint[] colorAtDegree = new uint[181];

    public byte[] Buffer => this.pixels;
    public int Width => this.width;
    public int Height => this.height;

    public Dial(Image artwork, int height) {
        this.width = artwork.Width;
        this.height = height;
        this.canvas = Canvas.Create(this.width, height, PixelFormat.Rgb565);
        this.canvas.DrawImage(artwork, 0, 0);
        this.pixels = this.canvas.Buffer;

        // Find the arc: its strongly colored pixels near the arc's radius
        var found = new List<(int Pixel, float Degrees, float Weight, uint Color)>();
        var brightest = new int[181];
        for (var y = 0; y < height; y++) {
            for (var x = 0; x < this.width; x++) {
                var (r, g, b) = Get(y * this.width + x);
                var (degrees, radius) = DialPosition(x + 0.5, y + 0.5);
                if (radius < 0.80 || radius > 1.25) continue;
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                if (max == 0) continue;
                var saturation = (max - min) / (double)max;
                var value = max / 255.0;
                var weight = Clamp((saturation - 0.4) / 0.3) * Clamp((value - 0.12) / 0.3);
                if (weight <= 0) continue;
                var color = (uint)(r << 16 | g << 8 | b);
                found.Add((y * this.width + x, (float)degrees, (float)weight, color));

                var whole = (int)Math.Round(degrees);
                if (whole >= 0 && whole <= 180 && Math.Abs(radius - 1) < 0.03 && max + r + g + b > brightest[whole]) {
                    brightest[whole] = max + r + g + b;
                    this.colorAtDegree[whole] = color;
                }
            }
        }
        found.Sort((a, b) => a.Degrees.CompareTo(b.Degrees));
        this.arcPixel = found.Select(p => p.Pixel).ToArray();
        this.arcDegrees = found.Select(p => p.Degrees).ToArray();
        this.arcWeight = found.Select(p => p.Weight).ToArray();
        this.arcColor = found.Select(p => p.Color).ToArray();
        this.arcLit = found.Select(p => Dimmed(p.Color, 1)).ToArray();
        this.arcUnlit = found.Select(p => Dimmed(p.Color, 1 - p.Weight * (1 - UnlitBrightness))).ToArray();
        for (var d = 1; d <= 180; d++) {
            if (this.colorAtDegree[d] == 0) this.colorAtDegree[d] = this.colorAtDegree[d - 1];
        }

        // The hub, as the artwork has it
        var hub = new List<int>();
        for (var y = (int)(PivotY - HubRadius); y <= (int)(PivotY + HubRadius); y++) {
            for (var x = (int)(PivotX - HubRadius); x <= (int)(PivotX + HubRadius); x++) {
                double dx = x + 0.5 - PivotX, dy = y + 0.5 - PivotY;
                if (dx * dx + dy * dy <= HubRadius * HubRadius) hub.Add(y * this.width + x);
            }
        }
        this.hubPixel = hub.ToArray();
        this.hubColor = hub.Select(p => (ushort)(this.pixels[p * 2] | this.pixels[p * 2 + 1] << 8)).ToArray();

        // Start with the whole arc dimmed
        this.arcLayer = (byte[])this.pixels.Clone();
        for (var i = 0; i < this.arcPixel.Length; i++) Write(this.arcLayer, this.arcPixel[i], this.arcUnlit[i]);
    }

    /// <summary>The arc's color (0xRRGGBB) at this angle (0 to 180 degrees).</summary>
    public uint ColorAt(int degrees) => this.colorAtDegree[Math.Clamp(degrees, 0, 180)];

    /// <summary>Draws the dial with the needle at this angle (0 to 180 degrees).</summary>
    public void Draw(double degrees) {
        LightArc(degrees);
        System.Buffer.BlockCopy(this.arcLayer, 0, this.pixels, 0, this.arcLayer.Length);
        DrawNeedle(degrees);
        for (var i = 0; i < this.hubPixel.Length; i++) Write(this.pixels, this.hubPixel[i], this.hubColor[i]);
    }

    // Lights the arc up to this angle. Only the pixels between the last
    // angle and this one change.
    void LightArc(double degrees) {
        var from = Math.Min(this.arcShownAt, degrees);
        var to = Math.Max(this.arcShownAt, degrees) + FadeDegrees;
        this.arcShownAt = degrees;

        // The first pixel at or past "from" (the pixels are sorted by angle)
        int first = 0, last = this.arcDegrees.Length;
        while (first < last) {
            var middle = (first + last) / 2;
            if (this.arcDegrees[middle] < from) first = middle + 1; else last = middle;
        }

        for (var i = first; i < this.arcDegrees.Length && this.arcDegrees[i] < to; i++) {
            var past = (this.arcDegrees[i] - degrees) / FadeDegrees;
            var color = past <= 0 ? this.arcLit[i]
                      : past >= 1 ? this.arcUnlit[i]
                      : Dimmed(this.arcColor[i], 1 - this.arcWeight[i] * past * (1 - UnlitBrightness));
            Write(this.arcLayer, this.arcPixel[i], color);
        }
    }

    void DrawNeedle(double degrees) {
        // The tip sits on the flattened arc, so it points at the artwork's marks
        var radians = degrees * Math.PI / 180;
        var tipX = PivotX - NeedleReach * Math.Cos(radians);
        var tipY = PivotY - NeedleReach * Flattening * Math.Sin(radians);
        var length = Math.Sqrt((tipX - PivotX) * (tipX - PivotX) + (tipY - PivotY) * (tipY - PivotY));
        double ux = (tipX - PivotX) / length, uy = (tipY - PivotY) / length;   // towards the tip
        double tailX = PivotX - ux * TailLength, tailY = PivotY - uy * TailLength;

        // How the needle narrows from the hub to the tip and to the tail end
        var tipTaper = (TipHalfWidth - HubHalfWidth) / length;
        var tailTaper = (TailHalfWidth - HubHalfWidth) / TailLength;

        const double Reach = HubHalfWidth + GlowWidth + 1;   // farthest lit pixel from the centre line
        var left = Math.Max(0, (int)(Math.Min(tipX, tailX) - Reach));
        var right = Math.Min(this.width - 1, (int)(Math.Max(tipX, tailX) + Reach));
        var top = Math.Max(0, (int)(Math.Min(tipY, tailY) - Reach));
        var bottom = Math.Min(this.height - 1, (int)(Math.Max(tipY, tailY) + Reach));

        var px = this.pixels;
        for (var y = top; y <= bottom; y++) {
            var ry = y + 0.5 - PivotY;

            // On this row, only the pixels within Reach of the centre line
            int x0 = left, x1 = right;
            if (Math.Abs(uy) > 0.02) {
                var a = (ry * ux - Reach) / uy;
                var b = (ry * ux + Reach) / uy;
                if (a > b) (a, b) = (b, a);
                x0 = Math.Max(left, (int)Math.Floor(a + PivotX - 0.5));
                x1 = Math.Min(right, (int)Math.Ceiling(b + PivotX - 0.5));
            }

            var rx = x0 + 0.5 - PivotX;
            var along = rx * ux + ry * uy;   // from the hub towards the tip
            var side = rx * uy - ry * ux;    // from the centre line, signed
            var i = (y * this.width + x0) * 2;
            for (var x = x0; x <= x1; x++, along += ux, side += uy, i += 2) {
                if (along < -TailLength - GlowWidth || along > length + GlowWidth) continue;
                var across = side < 0 ? -side : side;
                var halfWidth = along >= 0 ? HubHalfWidth + tipTaper * along : HubHalfWidth - tailTaper * along;
                if (across > halfWidth + GlowWidth) continue;

                var old = px[i] | px[i + 1] << 8;
                double r = (old >> 11 & 0x1F) << 3, g = (old >> 5 & 0x3F) << 2, b = (old & 0x1F) << 3;

                // The red glow around the needle, fading out past both ends
                var glow = across > halfWidth ? 1 - (across - halfWidth) / GlowWidth : 1;
                glow *= glow * GlowStrength;
                var beyond = along - length > -TailLength - along ? along - length : -TailLength - along;
                if (beyond > 0) glow *= 1 - beyond / GlowWidth;
                r += (255 - r) * glow;
                if (g > 40) g += (40 - g) * glow;
                b -= b * glow;

                // The needle: red, white-hot along its centre line, with
                // smooth (anti-aliased) edges and ends
                var cover = halfWidth - across + 0.5;
                if (cover > 0) {
                    if (cover > 1) cover = 1;
                    var ends = (length - along < along + TailLength ? length - along : along + TailLength) + 0.5;
                    if (ends < 1) cover *= ends > 0 ? ends : 0;
                    var coreWidth = halfWidth * 0.45 > 0.6 ? halfWidth * 0.45 : 0.6;
                    var core = 1 - across / coreWidth;
                    if (core < 0) core = 0;
                    r += (255 - r) * cover;
                    g += (45 + 170 * core - g) * cover;
                    b += (25 + 150 * core - b) * cover;
                }

                var color = (int)r >> 3 << 11 | (int)g >> 2 << 5 | (int)b >> 3;
                px[i] = (byte)color;
                px[i + 1] = (byte)(color >> 8);
            }
        }
    }

    // A pixel's angle on the dial (0 at the 0 mark, 180 at the 180 mark) and
    // its distance from the hub (1 on the arc)
    static (double Degrees, double Radius) DialPosition(double x, double y) {
        var dx = x - PivotX;
        var up = (PivotY - y) / Flattening;
        var degrees = Math.Atan2(up, -dx) * 180 / Math.PI;
        if (degrees < -90) degrees += 360;   // just below the 180 mark
        return (degrees, Math.Sqrt(dx * dx + up * up) / ArcRadius);
    }

    // A 0xRRGGBB color at this brightness (0 to 1), as RGB565
    static ushort Dimmed(uint rgb, double brightness) {
        var r = (int)((rgb >> 16 & 0xFF) * brightness);
        var g = (int)((rgb >> 8 & 0xFF) * brightness);
        var b = (int)((rgb & 0xFF) * brightness);
        return (ushort)(r >> 3 << 11 | g >> 2 << 5 | b >> 3);
    }

    // RGB565 pixels are two bytes each, low byte first
    (int R, int G, int B) Get(int pixel) {
        var px = this.pixels[pixel * 2] | this.pixels[pixel * 2 + 1] << 8;
        return ((px >> 11 & 0x1F) << 3, (px >> 5 & 0x3F) << 2, (px & 0x1F) << 3);
    }

    static void Write(byte[] buffer, int pixel, ushort color) {
        buffer[pixel * 2] = (byte)color;
        buffer[pixel * 2 + 1] = (byte)(color >> 8);
    }

    static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
