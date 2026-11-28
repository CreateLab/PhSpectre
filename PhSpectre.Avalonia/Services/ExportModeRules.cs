using System.Collections.Generic;
using System.Linq;
using PhSpectre.Models;

namespace PhSpectre.Avalonia.Services;

public static class ExportModeRules
{
    public static IReadOnlyList<ExportMode> AvailableModes(int selectedCount) => selectedCount switch
    {
        <= 1 => new[] { ExportMode.Card, ExportMode.InfoOnly, ExportMode.Recipe },
        _ => new[] { ExportMode.Collage, ExportMode.CollageInfoOnly }
    };

    public static ExportMode ClosestValidMode(ExportMode current, int selectedCount)
    {
        var available = AvailableModes(selectedCount);
        if (selectedCount <= 0 || available.Contains(current))
            return current;

        return current switch
        {
            ExportMode.Card => ExportMode.Collage,
            ExportMode.Collage => ExportMode.Card,
            ExportMode.InfoOnly => ExportMode.CollageInfoOnly,
            ExportMode.CollageInfoOnly => ExportMode.InfoOnly,
            ExportMode.Recipe => ExportMode.Collage,
            _ => available[0]
        };
    }
}
