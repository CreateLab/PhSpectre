using PhSpectre.Models;

namespace PhSpectre.Qr;

public static class QrModeGuidance
{
    public static QrContentPreset RecommendedPreset(ExportMode mode) => mode switch
    {
        ExportMode.Recipe => QrContentPreset.CameraLensAndPhotoInfo,
        ExportMode.InfoOnly or ExportMode.CollageInfoOnly => QrContentPreset.RecipeOnly,
        _ => QrContentPreset.CameraLensPhotoInfoAndRecipe,
    };

    public static bool DuplicatesCardText(ExportMode mode, QrContentPreset preset) => mode switch
    {
        ExportMode.Recipe => preset is QrContentPreset.CameraAndRecipe or QrContentPreset.CameraLensPhotoInfoAndRecipe
            or QrContentPreset.CameraPhotoInfoAndRecipe or QrContentPreset.RecipeOnly,
        ExportMode.InfoOnly or ExportMode.CollageInfoOnly => preset == QrContentPreset.CameraLensAndPhotoInfo,
        _ => false,
    };
}
