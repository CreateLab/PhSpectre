# Looks (LUTs and presets)

Defaults; the user's request wins.

- Get white balance and highlights right, add the look, then even out brightness (match_skin) and fine-tune per photo.
- list_looks gives a description of each. Pick a few candidates and compare them with preview_looks on this very photo instead of choosing by name.
- Strength 40..80 usually looks better than 100.
- After applying, check skin, the sky and deep shadows; correct with exposure or shadows on top.
- People, soft and filmic: Peach (warm, kind to skin) or Soft Coral (more matte and cinematic) at 40..60. Teal-and-orange and Neon looks shift skin and coloured clothes.
- Match the mood: Portrait for people, Film for everyday scenes, Cinema and Neon for night and city, B&W when colour distracts. Historic, Alt process and Toy camera are strong effects: use them when the user asks for that character.

## Soft cinematic finish

When the user asks for a softer, filmic or "nicer" picture. Build it by hand on top of correct exposure, no LUT needed:
- curves master [[0,14],[64,60],[128,130],[192,196],[255,242]]: lifted blacks, rolled-off highlights.
- highlights -30, clarity -8, saturation -6, vibrance 8.
- grade {"shadow_hue": 200, "shadow_amount": 10, "high_hue": 38, "high_amount": 10}: cool shadows, warm highlights.
- glow 8, vignette -12, grain 8 (no grain on noisy shots).
Check that skin stays natural and whites do not turn grey. Use the same values across a series.
