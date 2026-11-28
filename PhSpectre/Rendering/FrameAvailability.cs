using PhSpectre.Localization;
namespace PhSpectre.Rendering;

public enum FrameType { None, Border, Card, RecipeCard, Film }

public readonly record struct FrameAvailabilityResult(bool Available, string? Reason);

public static class FrameAvailability
{
    public static FrameAvailabilityResult Check(FrameType type, bool hasExifRecipe, bool lookApplied)
    {
        if (type != FrameType.RecipeCard) return new(true, null);
        if (lookApplied) return new(false, Loc.T("a Look is applied. Remove the Look to use Recipe card."));
        if (!hasExifRecipe) return new(false, Loc.T("no film recipe found in this photo (not a Fujifilm JPEG, or EXIF was removed)."));
        return new(true, null);
    }

    public static FrameType Resolve(FrameType type, bool hasExifRecipe, bool lookApplied) =>
        Check(type, hasExifRecipe, lookApplied).Available ? type : FrameType.Card;
}
