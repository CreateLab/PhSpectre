# Landscapes, cities, architecture

Defaults; the user's request wins.

- The horizon must be level. Put it on the upper third if the ground is interesting, on the lower third if the sky is; the middle only for reflections and symmetry.
- A foreground element or leading lines add depth; keep them in the crop.
- Buildings leaning inwards: keystone_v. Barrel distortion: distortion.
- Bright sky, dark ground: highlights -30..-60, shadows +20..+40, or a linear mask over the sky with exposure -0.3..-0.8.
- Depth: dehaze 10..25, clarity 5..20, vibrance 10..25.
- Colour: the mixer (hsl) is safer than global saturation, e.g. luminance_blue -10..-20 for a deeper sky; keep greens from turning neon.
- Golden hour: keep it warm.
