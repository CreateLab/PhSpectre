using System.Buffers.Binary;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhSpectre.Services.Raw;

internal static class Cr3Exif
{
    private const int MaxBlob = 1 << 20;

    public static ExifProfile? Read(Stream stream)
    {
        var blobs = new Dictionary<string, byte[]>();
        Walk(stream, 0, stream.Length, 0, blobs);

        if (!blobs.TryGetValue("CMT1", out var ifd0)) return null;
        ExifProfile profile;
        try { profile = new ExifProfile(ifd0); }
        catch (Exception) { return null; }

        foreach (var key in new[] { "CMT2", "CMT3" })
        {
            if (!blobs.TryGetValue(key, out var blob)) continue;
            try
            {
                var source = new ExifProfile(blob);
                Copy(source, profile, ExifTag.ExposureTime);
                Copy(source, profile, ExifTag.FNumber);
                Copy(source, profile, ExifTag.FocalLength);
                Copy(source, profile, ExifTag.ISOSpeedRatings);
                Copy(source, profile, ExifTag.LensModel);
                Copy(source, profile, ExifTag.DateTimeOriginal);
                Copy(source, profile, ExifTag.ExposureBiasValue);
            }
            catch (Exception) { }
        }
        return profile;
    }

    private static void Copy<T>(ExifProfile from, ExifProfile to, ExifTag<T> tag)
    {
        if (from.TryGetValue(tag, out var value) && value.Value is { } v) to.SetValue(tag, v);
    }

    private static void Walk(Stream stream, long start, long end, int depth, Dictionary<string, byte[]> blobs)
    {
        Span<byte> head = stackalloc byte[16];
        long p = start;
        while (p + 8 <= end)
        {
            stream.Position = p;
            if (stream.Read(head[..8]) != 8) return;
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            string type = System.Text.Encoding.ASCII.GetString(head.Slice(4, 4));
            long headerSize = 8;
            if (size == 1)
            {
                if (stream.Read(head[8..16]) != 8) return;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head[8..]);
                headerSize = 16;
            }
            else if (size == 0) size = end - p;
            if (size < headerSize || p + size > end) return;

            long bodyStart = p + headerSize, bodyEnd = p + size;
            if (type is "CMT1" or "CMT2" or "CMT3")
            {
                int length = (int)Math.Min(bodyEnd - bodyStart, MaxBlob);
                var blob = new byte[length];
                stream.Position = bodyStart;
                stream.ReadExactly(blob);
                blobs[type] = blob;
            }
            else if (depth < 3 && type == "moov") Walk(stream, bodyStart, bodyEnd, depth + 1, blobs);
            else if (depth < 3 && type == "uuid" && bodyEnd - bodyStart > 16) Walk(stream, bodyStart + 16, bodyEnd, depth + 1, blobs);

            p += size;
        }
    }
}
