// The character's pictures on the display (the round screen, Gc9a01.cs),
// through DisplayController.

using GHIElectronics.Endpoint.Devices.Display;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace Chatbot;

internal sealed class Screen {
    private readonly DisplayController display;

    /// <summary>Draws on <paramref name="display"/>, which must be enabled</summary>
    public Screen(DisplayController display) {
        this.display = display;
        // Black background behind the character, drawn once. Later Show calls
        // only touch the character's rectangle, so the border stays black.
        display.Flush(new byte[display.Width * display.Height * 2]);
    }

    /// <summary>
    /// Puts an RGB565 picture on the screen, centered. A picture smaller than
    /// the screen leaves the border untouched (black, as the constructor set).
    /// </summary>
    public void Show(byte[] picture, int pictureWidth, int pictureHeight) {
        var x = (this.display.Width - pictureWidth) / 2;
        var y = (this.display.Height - pictureHeight) / 2;
        this.display.Flush(picture.AsSpan(0, pictureWidth * pictureHeight * 2), PixelFormat.Format16bppRgb565,
                           x, y, pictureWidth, pictureHeight);
    }
}
