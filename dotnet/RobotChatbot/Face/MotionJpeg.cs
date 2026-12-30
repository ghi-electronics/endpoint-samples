// A clip: JPEG pictures one after another in a file. The file is mapped, not
// read into the program's memory: its pages stay in Linux's file cache, which
// gives them back when memory runs short (the board has only 128 MB).

using System.IO.MemoryMappedFiles;

namespace Chatbot;

internal sealed unsafe class MotionJpeg : IDisposable {
    private readonly MemoryMappedFile file;
    private readonly MemoryMappedViewAccessor view;
    private readonly byte* data;
    private readonly (int Start, int Length)[] frames;

    /// <param name="path">The clip's file</param>
    /// <param name="count">The number of pictures it must have; null: any</param>
    public MotionJpeg(string path, int? count = null) {
        var size = checked((int)new FileInfo(path).Length);
        this.file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        this.view = this.file.CreateViewAccessor(0, size, MemoryMappedFileAccess.Read);
        byte* start = null;
        this.view.SafeMemoryMappedViewHandle.AcquirePointer(ref start);
        this.data = start + this.view.PointerOffset;

        var all = new ReadOnlySpan<byte>(this.data, size);
        ReadOnlySpan<byte> marker = [0xFF, 0xD8, 0xFF];
        var found = new List<(int, int)>(count ?? 256);
        if (size < 4 || !all.StartsWith(marker)) {
            this.Dispose();
            throw new InvalidDataException($"{path} is not a motion JPEG file");
        }
        for (var at = 0; at + 3 < size;) {
            var next = all[(at + 3)..].IndexOf(marker);
            var length = next < 0 ? size - at : next + 3;
            found.Add((at, length));
            at += length;
        }
        if (count is not null && found.Count != count) {
            this.Dispose();
            throw new InvalidDataException($"{path} has {found.Count} pictures, expected {count}");
        }
        this.frames = found.ToArray();
    }

    public int Count => this.frames.Length;

    /// <summary>One JPEG picture (valid until the clip is disposed)</summary>
    public ReadOnlySpan<byte> this[int index] => new(this.data + this.frames[index].Start, this.frames[index].Length);

    public void Dispose() {
        this.view.SafeMemoryMappedViewHandle.ReleasePointer();
        this.view.Dispose();
        this.file.Dispose();
    }
}
