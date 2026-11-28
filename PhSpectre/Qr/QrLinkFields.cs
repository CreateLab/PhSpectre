using PhSpectre.Models;

namespace PhSpectre.Qr;

public sealed record QrLinkFields(
    string? Camera,
    string? Lens,
    string? Focal,
    string? Aperture,
    string? Shutter,
    string? Iso,
    FilmRecipe? Recipe,
    string? Note);
