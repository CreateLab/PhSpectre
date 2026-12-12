# PhSpectre

Open a photo, give it a look, frame it, export it. Grade with 98 built-in looks, adjust just the sky or just a person, wrap the result in a card with its colour palette, or put it on a film edge with the shot data printed on it. Fujifilm shooter? Read the film recipe from your JPEG and write it back into the camera over USB.

Everything runs on your device. No account, no ads, no uploads.

<a href="https://play.google.com/store/apps/details?id=com.createlab.phspectre"><img src="screens/google-play.png" height="56" alt="Get it on Google Play"></a>

**[Download the latest release](https://github.com/CreateLab/PhSpectre/releases/latest)** — Windows, Linux, macOS, Android (APK).

![Pick a look and see it on your photo](screens/edit-look.jpg)

## Features

- **98 looks** — Two Tone, Neon, Games, Cinema, Film, Trends, Portrait, B&W, Historic, Alt process, Toy camera, Negative. Every tile is rendered on *your* photo. Bring your own `.xmp` presets and `.cube` LUTs.
- **Real editing** — crop, light, colour (HSL, a hue ring that shows the photo's colours and replaces a chosen range, tone curves), glow, halation, grain, skin retouch, AI denoise. Each photo keeps its edits.
- **Masks** — adjust only a person, their skin, hair or clothes, the main subject, a gradient or whatever you brush. Add, subtract, invert.
- **Frames** — a plain border, a **Card** with palette swatches and camera info, a **Recipe** card, or a **Film** edge with sprocket holes and real shot data.
- **Collage** — several photos on one card with a single palette pooled across all of them.
- **QR code** — keep the card clean and let a scan carry the camera, lens and recipe.
- **Fujifilm recipes** — read the in-camera recipe from a photo, browse community recipes, write them into your camera's custom slots (X-T5, X-M5).
- **Open** — JPEG, HEIF, TIFF and camera RAW (Canon, Nikon, Sony, Fujifilm, Panasonic, Olympus, Pentax, Adobe DNG and more). By default RAW opens through its embedded full-size JPEG preview, so colour is the camera's own; turn on Develop RAW in Settings to develop the sensor data with LibRaw instead (falls back to the preview if that fails).
- **Export** — JPEG or PNG, full size or social presets. Your originals are never touched.

## Frames

**Card** — the palette is taken from the graded photo, with camera info and an optional QR.

![Card frame](screens/edit-frame-card.jpg)

**Film** — eleven edges (135, half-frame, 120), with the look's name, shutter, aperture, ISO and frame number printed the way they are on real film.

![Film frame](screens/edit-frame-film.jpg)

**Recipe** — the Fujifilm film recipe of your shot as a shareable card.

![Recipe card](screens/edit-frame-recipe.jpg)

## Masks

Darken the sky, lift a face, sharpen a subject, all in one photo.

![Masks](screens/edit-masks.jpg)

## Collage

![Collage](screens/collage.jpg)

## Camera

Browse 100+ recipes with credits to their authors, preview them on a sample photo, save your favourites.

![Recipe library](screens/camera-library.jpg)

Plug in a Fujifilm body and write a recipe into a slot. The slot is backed up first and every setting is read back after writing.

![Connect a camera](screens/camera-connect.jpg)

## MCP (desktop)

The robot button in the top bar starts a local MCP server at `http://127.0.0.1:8765/mcp`, off by default. An AI assistant can then open a folder, rank its photos by technical quality, pick a photo, change adjustments (including texture, dehaze, defringe and colour grading), the colour mixer, curves and colour replacement, crop, framing and auto straighten, add masks (main subject, person, skin, area, radial, linear) and place or resize them, apply a LUT, preset or saved look, undo, reset everything, export, and check the result as a light JPEG preview (optionally with a mask drawn over it) or as a cheap numeric histogram of the whole picture, a region or a mask, all live in the window. The server also tells the assistant how to edit: short instructions, guides on composition and genres, an analysis of the photo (tilt, exposure, colour cast, noise, where the face or subject is), a before/after preview and thumbnails of looks on the current photo. Only programs on the same computer can connect.

```
claude mcp add --transport http phspectre http://127.0.0.1:8765/mcp
```

## Export

![Export](screens/edit-export.jpg)

A finished recipe card with a QR code — the card stays minimal, the full recipe is one scan away:

<p>
  <img src="screens/recipe-card-export.jpg" width="49%" alt="Exported recipe card with a QR code" />
</p>

---

PhSpectre is an independent app, not affiliated with Fujifilm. Writing recipes to a camera with third-party software may void the manufacturer's warranty. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Google Play and the Google Play logo are trademarks of Google LLC.
