using System.Buffers.Binary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Icc;
using SixLabors.ImageSharp.PixelFormats;

namespace PhSpectre.Services;

public static class IccToSrgb
{
    private static readonly float[] ToSrgbRows =
    [
         3.1338561f, -1.6168667f, -0.4906146f,
        -0.9787684f,  1.9161415f,  0.0334540f,
         0.0719453f, -0.2289914f,  1.4052427f,
    ];

    private static readonly Lazy<byte[]> EncodeTable = new(() =>
    {
        var table = new byte[4097];
        for (int i = 0; i <= 4096; i++) table[i] = (byte)Math.Clamp((int)MathF.Round(Encode(i / 4096f) * 255f), 0, 255);
        return table;
    });

    public static bool TryConvert(Image<Rgb24> image, IccProfile profile)
    {
        byte[] bytes;
        try { bytes = profile.ToByteArray(); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { return false; }
        return TryConvert(image, bytes);
    }

    public static bool TryConvert(Image<Rgb24> image, byte[] profile)
    {
        if (!TryRead(profile, out var columns, out var curves)) return false;
        var linear = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            linear[c] = new float[256];
            for (int v = 0; v < 256; v++) linear[c][v] = Math.Clamp(curves[c](v / 255f), 0f, 1f);
        }
        var matrix = Multiply(ToSrgbRows, columns);
        if (IsSrgbLike(matrix, linear)) return false;
        var encode = EncodeTable.Value;

        image.ProcessPixelRows(rows =>
        {
            for (int y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) row[x] = Map(row[x], matrix, linear, encode);
            }
        });
        return true;
    }

    private static Rgb24 Map(Rgb24 p, float[] m, float[][] linear, byte[] encode)
    {
        float r = linear[0][p.R], g = linear[1][p.G], b = linear[2][p.B];
        float tr = m[0] * r + m[1] * g + m[2] * b;
        float tg = m[3] * r + m[4] * g + m[5] * b;
        float tb = m[6] * r + m[7] * g + m[8] * b;
        return new Rgb24(encode[Index(tr)], encode[Index(tg)], encode[Index(tb)]);
    }

    private static int Index(float v) => (int)(Math.Clamp(v, 0f, 1f) * 4096f + 0.5f);

    private static bool IsSrgbLike(float[] matrix, float[][] linear)
    {
        foreach (var (r, g, b) in new (byte, byte, byte)[] { (255, 0, 0), (0, 255, 0), (0, 0, 255), (128, 128, 128), (200, 120, 60) })
        {
            var mapped = Map(new Rgb24(r, g, b), matrix, linear, EncodeTable.Value);
            if (Math.Abs(mapped.R - r) > 2 || Math.Abs(mapped.G - g) > 2 || Math.Abs(mapped.B - b) > 2) return false;
        }
        return true;
    }

    private static float Encode(float v) => v <= 0.0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;

    private static float[] Multiply(float[] a, float[] b)
    {
        var o = new float[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                o[r * 3 + c] = a[r * 3] * b[c] + a[r * 3 + 1] * b[3 + c] + a[r * 3 + 2] * b[6 + c];
        return o;
    }

    private static bool TryRead(byte[] icc, out float[] matrix, out Func<float, float>[] curves)
    {
        matrix = new float[9];
        curves = new Func<float, float>[3];
        if (icc.Length < 132 || Sig(icc, 16) != "RGB ") return false;
        var tags = new Dictionary<string, (int Offset, int Size)>();
        int count = (int)Math.Min(U32(icc, 128), 200);
        for (int i = 0; i < count && 132 + i * 12 + 12 <= icc.Length; i++)
        {
            int at = 132 + i * 12;
            long offset = U32(icc, at + 4), size = U32(icc, at + 8);
            if (offset + size <= icc.Length && size >= 8) tags[Sig(icc, at)] = ((int)offset, (int)size);
        }
        string[] columns = ["rXYZ", "gXYZ", "bXYZ"], trcs = ["rTRC", "gTRC", "bTRC"];
        for (int c = 0; c < 3; c++)
        {
            if (!tags.TryGetValue(columns[c], out var xyz) || xyz.Size < 20 || Sig(icc, xyz.Offset) != "XYZ ") return false;
            for (int r = 0; r < 3; r++) matrix[r * 3 + c] = S15(icc, xyz.Offset + 8 + r * 4);
            if (!tags.TryGetValue(trcs[c], out var trc) || Curve(icc, trc.Offset, trc.Size) is not { } curve) return false;
            curves[c] = curve;
        }
        return true;
    }

    private static Func<float, float>? Curve(byte[] d, int at, int size)
    {
        string type = Sig(d, at);
        if (type == "curv" && size >= 12)
        {
            uint n = U32(d, at + 8);
            if (n == 0) return x => x;
            if (n == 1) { float g = U16(d, at + 12) / 256f; return x => MathF.Pow(x, g); }
            if (12 + n * 2 > size) return null;
            var table = new float[n];
            for (int i = 0; i < n; i++) table[i] = U16(d, at + 12 + i * 2) / 65535f;
            return x =>
            {
                float pos = Math.Clamp(x, 0f, 1f) * (table.Length - 1);
                int i = Math.Min((int)pos, table.Length - 2);
                return table[i] + (table[i + 1] - table[i]) * (pos - i);
            };
        }
        if (type == "para" && size >= 16)
        {
            int kind = U16(d, at + 8);
            int[] used = [1, 3, 4, 5, 7];
            if (kind > 4 || 12 + used[kind] * 4 > size) return null;
            float P(int i) => i < used[kind] ? S15(d, at + 12 + i * 4) : 0f;
            float g = P(0), a = P(1), b = P(2), c = P(3), dd = P(4), e = P(5), f = P(6);
            return kind switch
            {
                0 => x => MathF.Pow(x, g),
                1 => x => x >= -b / a ? MathF.Pow(a * x + b, g) : 0f,
                2 => x => x >= -b / a ? MathF.Pow(a * x + b, g) + c : c,
                3 => x => x >= dd ? MathF.Pow(a * x + b, g) : c * x,
                _ => x => x >= dd ? MathF.Pow(a * x + b, g) + e : c * x + f,
            };
        }
        return null;
    }

    private static string Sig(byte[] d, int at) => System.Text.Encoding.ASCII.GetString(d, at, 4);
    private static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at));
    private static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));
    private static float S15(byte[] d, int at) => BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at)) / 65536f;
}
