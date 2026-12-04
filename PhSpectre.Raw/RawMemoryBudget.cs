namespace PhSpectre.Raw;

public static class RawMemoryBudget
{
    private const long SensorBytesPerPixel = 2;
    private const long OutputBytesPerPixel = 17;

    public static long Estimate(long width, long height, bool half)
    {
        var pixels = width * height;
        return pixels * SensorBytesPerPixel + (half ? pixels / 4 : pixels) * OutputBytesPerPixel;
    }

    public static bool Fits(long width, long height, bool half, long fileBytes, long availableMemory) =>
        Estimate(width, height, half) + fileBytes <= availableMemory / 2;

    public static long DefaultAvailable() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
}
