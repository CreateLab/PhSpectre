---
name: phspectre-localization
description: Add or change UI strings in PhSpectre. Use whenever a new label, button, tooltip, message or dialog text is added to XAML or C#, or when LocalizationTests fails.
---

# PhSpectre localization

The app UI is English, Russian and Spanish only. No Chinese.

## Rules

- XAML: `{l:T 'English text'}`. C#: `Loc.T`, `Loc.F` (format), `Loc.N` (plural).
- Add the same English key to `PhSpectre/Localization/ru.json` and `es.json`. `LocalizationTests` fails if a key is missing.
- Keep untranslated: LUT, ISO, EXIF, JPEG, Fujifilm menu values, look/preset/film-style names, store texts, README, the exported card.
- Terms that are not normally translated stay as they are.
- Phone: portrait layout only, so check long Russian/Spanish strings in portrait.

## Check

`dotnet test PhSpecre.Tests --filter LocalizationTests`
