using System;
using PhSpectre.Localization;

namespace PhSpectre.Avalonia.Localization;

public sealed class TExtension(string key)
{
    public string ProvideValue(IServiceProvider _) => Loc.T(key);
}
