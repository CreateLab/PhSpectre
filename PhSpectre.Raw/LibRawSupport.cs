using PhSpectre.Services.Raw;

namespace PhSpectre.Raw;

public static class LibRawSupport
{
    public static string? Version { get; private set; }

    public static bool TryRegister(LibRawOptions? options = null)
    {
        try
        {
            Version = LibRawNative.Version();
            if (string.IsNullOrEmpty(Version)) return false;
            RawDevelopment.Use(new LibRawDeveloper(options));
            return true;
        }
        catch (Exception)
        {
            RawDevelopment.Use(null);
            return false;
        }
    }
}
