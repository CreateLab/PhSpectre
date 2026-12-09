namespace PhSpectre.Services.Raw;

public static class RawPreviewExtractor
{
    private const int ScanChunk = 1 << 20;
    private const int MaxSegments = 256;

    public readonly record struct Preview(long Offset, int Length, int Width, int Height);

    public static Preview? Find(Stream stream)
    {
        var candidates = new List<(long Offset, int Width, int Height)>();

        var buffer = new byte[ScanChunk + 2];
        long chunkStart = 0;
        int carry = 0;
        stream.Position = 0;

        while (true)
        {
            int read = stream.Read(buffer, carry, ScanChunk);
            int total = carry + read;
            if (total < 3) break;

            int searchEnd = total - 2;
            int from = 0;
            while (from < searchEnd)
            {
                int hit = buffer.AsSpan(from, searchEnd - from).IndexOf((byte)0xFF);
                if (hit < 0) break;
                int at = from + hit;
                if (buffer[at + 1] == 0xD8 && buffer[at + 2] == 0xFF)
                {
                    long offset = chunkStart + at;
                    var dims = MeasureHeader(stream, offset);
                    if (dims is { } d) candidates.Add((offset, d.Width, d.Height));
                }
                from = at + 1;
            }

            if (read == 0) break;
            carry = 2;
            buffer[0] = buffer[total - 2];
            buffer[1] = buffer[total - 1];
            chunkStart += total - 2;
            stream.Position = chunkStart + 2;
        }

        foreach (var (offset, width, height) in candidates.OrderByDescending(c => (long)c.Width * c.Height))
        {
            long end = FindEnd(stream, offset);
            if (end > offset) return new Preview(offset, (int)(end - offset), width, height);
        }
        return null;
    }

    private static (int Width, int Height)? MeasureHeader(Stream stream, long start)
    {
        long p = start + 2;
        Span<byte> head = stackalloc byte[9];
        for (int i = 0; i < MaxSegments; i++)
        {
            if (!ReadAt(stream, p, head[..4])) return null;
            if (head[0] != 0xFF) return null;
            byte marker = head[1];
            if (marker == 0xFF) { p++; continue; }
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (!ReadAt(stream, p, head)) return null;
                int height = head[5] << 8 | head[6];
                int width = head[7] << 8 | head[8];
                return width > 0 && height > 0 ? (width, height) : null;
            }
            if (marker is 0xDA or 0xD9 or 0xC3 or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF)) return null;
            if (marker is 0x01 or (>= 0xD0 and <= 0xD8)) { p += 2; continue; }
            int length = head[2] << 8 | head[3];
            if (length < 2) return null;
            p += 2 + length;
        }
        return null;
    }

    private static long FindEnd(Stream stream, long start)
    {
        long p = start + 2;
        Span<byte> head = stackalloc byte[4];
        var chunk = new byte[1 << 16];

        for (int i = 0; i < MaxSegments * 8; i++)
        {
            stream.Position = p;
            int got = stream.Read(head);
            if (got < 2 || head[0] != 0xFF) return -1;
            byte marker = head[1];
            if (marker == 0xFF) { p++; continue; }
            if (marker == 0xD9) return p + 2;
            if (got < 4) return -1;
            if (marker is 0x01 or (>= 0xD0 and <= 0xD8) or 0x00) { p += 2; continue; }

            int length = head[2] << 8 | head[3];
            if (length < 2) return -1;
            p += 2 + length;
            if (marker != 0xDA) continue;

            stream.Position = p;
            while (true)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read < 2) return -1;
                int at = 0;
                bool found = false;
                while (at < read - 1)
                {
                    int hit = chunk.AsSpan(at, read - 1 - at).IndexOf((byte)0xFF);
                    if (hit < 0) break;
                    at += hit;
                    byte next = chunk[at + 1];
                    if (next == 0xFF) { at += 1; continue; }
                    if (next == 0x00 || next is >= 0xD0 and <= 0xD7) { at += 2; continue; }
                    found = true;
                    break;
                }
                if (found) { p += at; break; }
                p += read - 1;
                stream.Position = p;
            }
        }
        return -1;
    }

    private static bool ReadAt(Stream stream, long position, Span<byte> destination)
    {
        stream.Position = position;
        return stream.Read(destination) == destination.Length;
    }
}
