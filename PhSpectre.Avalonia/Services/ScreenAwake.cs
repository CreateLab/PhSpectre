using System;

namespace PhSpectre.Avalonia.Services;

public static class ScreenAwake
{
    public static Func<IDisposable>? Request { get; set; }

    public static IDisposable? Hold() => Request?.Invoke();
}
