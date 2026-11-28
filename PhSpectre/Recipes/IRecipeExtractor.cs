using PhSpectre.Models;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;

namespace PhSpectre.Recipes;

public interface IRecipeExtractor
{
    bool CanHandle(ExifProfile exif);
    FilmRecipe? Extract(ExifProfile exif);
}
