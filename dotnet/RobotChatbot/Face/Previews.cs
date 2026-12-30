// Small gray copies of a clip's pictures (<clip>.thumb, written by
// make-character), used to find the moment at which one clip can take over
// from another with the least jump: her head in the same place. Without these
// files she switches from wherever the clip is.

namespace Chatbot;

internal sealed class Previews {
    private const int Side = 48;
    private const int Size = Side * Side;      // one picture, one byte a pixel (make-character.ps1 has the same size)
    private readonly byte[] pixels;

    private Previews(byte[] pixels) => this.pixels = pixels;

    /// <summary>A clip's previews; null when there are none (or not one for each picture)</summary>
    public static Previews? Load(string folder, string clip, int count) {
        var path = Path.Combine(folder, clip + ".thumb");
        return File.Exists(path) && new FileInfo(path).Length == (long)count * Size ? new Previews(File.ReadAllBytes(path)) : null;
    }

    /// <summary>How different two pictures look: the average difference of their pixels, 0 to 255</summary>
    public double Difference(int picture, Previews other, int otherPicture) {
        var a = this.pixels.AsSpan(picture * Size, Size);
        var b = other.pixels.AsSpan(otherPicture * Size, Size);
        var sum = 0;
        for (var i = 0; i < Size; i++) {
            sum += Math.Abs(a[i] - b[i]);
        }
        return (double)sum / Size;
    }

    /// <summary>
    /// For each picture up to <paramref name="last"/>, how far her mouth is from its closed
    /// pose in the first picture: the average difference of the pixels around it
    /// </summary>
    public double[] Mouth(int last) {
        // where the mouth is in the picture (the face fills it, the chin at 90% of the height)
        const int Top = 29, Bottom = 42, Left = 14, Right = 34;
        var mouth = new double[last + 1];
        for (var picture = 0; picture <= last; picture++) {
            var sum = 0;
            for (var y = Top; y < Bottom; y++) {
                for (var x = Left; x < Right; x++) {
                    sum += Math.Abs(this.pixels[picture * Size + y * Side + x] - this.pixels[y * Side + x]);
                }
            }
            mouth[picture] = (double)sum / ((Bottom - Top) * (Right - Left));
        }
        return mouth;
    }
}
