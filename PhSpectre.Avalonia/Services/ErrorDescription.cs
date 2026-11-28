using System;
using System.IO;
using PhSpectre.Localization;
using SixLabors.ImageSharp;

namespace PhSpectre.Avalonia.Services;

internal static class ErrorDescription
{
    public static string Of(Exception e) => e switch
    {
        OutOfMemoryException => Loc.T("There is not enough memory for this photo."),
        UnknownImageFormatException or InvalidImageContentException => Loc.T("This file isn't a photo PhSpectre can read."),
        IOException or UnauthorizedAccessException => Loc.F("Couldn't read or write a file: {0}", e.Message),
        _ => Loc.F("Something went wrong: {0}", e.Message),
    };
}
