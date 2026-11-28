using global::Avalonia.Data.Converters;
using global::Avalonia.Media;

namespace PhSpectre.Avalonia.ViewModels;

public static class ProcessConverters
{
    public static readonly IValueConverter ActiveWeight =
        new FuncValueConverter<bool, FontWeight>(active => active ? FontWeight.SemiBold : FontWeight.Normal);
}
