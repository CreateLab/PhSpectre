using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using PhSpectre.Rendering;
using SixLabors.ImageSharp.Metadata.Profiles.Xmp;

namespace PhSpectre.Services;

public sealed record ExportedLook(string Name, double Strength);

public sealed record ExportSettingsNote(string App, string Os, PhotoAdjust Adjust, IReadOnlyList<ExportedLook> Looks,
    bool? RawDevelop, bool AiDenoised, int Masks, string Format, int? Quality, string Size)
{
    private static readonly XNamespace Adobe = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Own = "urn:phspectre:edit:1";

    public string ToJson()
    {
        var note = JsonSerializer.SerializeToNode(this with { Adjust = new PhotoAdjust() })!.AsObject();
        note[nameof(Adjust)] = Changes(Adjust);
        return note.ToJsonString();
    }

    public XmpProfile ToXmp()
    {
        var document = new XElement(Adobe + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", Adobe),
            new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf),
                new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""), new XAttribute(XNamespace.Xmlns + "phs", Own),
                    new XElement(Own + "Settings", ToJson()))));
        return new XmpProfile(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
    }

    public static string? Read(XmpProfile? profile) => profile?.GetDocument()?.Descendants(Own + "Settings").FirstOrDefault()?.Value;

    private static JsonObject Changes(PhotoAdjust adjust)
    {
        var plain = JsonSerializer.SerializeToNode(new PhotoAdjust())!.AsObject();
        var changed = JsonSerializer.SerializeToNode(adjust with { Spots = null, Profile = null })!.AsObject();
        foreach (var name in changed.Select(p => p.Key).ToList())
            if (JsonNode.DeepEquals(changed[name], plain[name])) changed.Remove(name);
        if (adjust.Spots is { } spots) changed["SpotCount"] = spots.Items.Length;
        if (adjust.Profile is { } lens) changed["LensProfile"] = lens.Name;
        return changed;
    }
}
