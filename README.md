# PhSpectre

Open a photo, give it a look, frame it, export it. PhSpectre grades a picture with
`.xmp` presets and `.cube` LUTs, wraps it in a border or a card that carries its colour palette,
camera info or — for Fujifilm shooters — the exact in-camera film recipe, and can write
that recipe straight into the camera over USB. Add a QR code and the card can stay clean
on the surface while carrying the full data underneath, one scan away.

**[Download the latest release](https://github.com/CreateLab/PhSpectre/releases/latest)** — Windows x64, Linux x64, macOS arm64, Android APK.

[![Build — Windows](https://github.com/CreateLab/PhSpectre/actions/workflows/build-windows.yml/badge.svg)](https://github.com/CreateLab/PhSpectre/actions/workflows/build-windows.yml)
[![Build — Linux](https://github.com/CreateLab/PhSpectre/actions/workflows/build-linux.yml/badge.svg)](https://github.com/CreateLab/PhSpectre/actions/workflows/build-linux.yml)
[![Build — macOS](https://github.com/CreateLab/PhSpectre/actions/workflows/build-macos.yml/badge.svg)](https://github.com/CreateLab/PhSpectre/actions/workflows/build-macos.yml)
[![Test](https://github.com/CreateLab/PhSpectre/actions/workflows/test.yml/badge.svg)](https://github.com/CreateLab/PhSpectre/actions/workflows/test.yml)

![Edit — pick a Look, see it on the photo](screens/edit-look.png)

## What it does

The app has three modes: **Edit** (one photo, three tabs: Look · Frame · Export), **Collage** (several photos, one card) and **Camera** (recipes and your camera's slots).

**Everything above is available on Android too** — the same Edit, Collage and Camera modes, looks and recipe writing over USB (OTG), with the layout adapted for tablets and phones.

- **Look** — 88 bundled looks sorted into categories (Two Tone, Neon, Games, Cinema, Film, Trends, Portrait, B&W, Historic, Alt process, Toy camera): 28 `.xmp` presets and 60 `.cube` LUTs, every tile rendered on *your* photo. A single Amount slider blends the look in; Glow and Halation under Effects add bloom around lights and neon and a film-like warm fringe. Import your own `.xmp` presets, `.cube` LUTs or a `.zip` of them; imports are kept between sessions, and favourites are one click away.
- **Frame** — None, a plain **Border**, a **Card** (palette swatches, camera info plate, QR), a **Recipe** card or a **Film** edge (sprocket holes with the shot data printed on them). Border, Card and Film are built on the graded photo, so a Look carries through to the export.
- **Export** — JPEG or PNG, original size, half size or a social preset (square, IG post, story, TG landscape). One Export button for everything, and "Export all" for a whole folder. The exported photo keeps its date, camera and lens; the location is never copied.
- **Each photo keeps its edits** — also after a restart. Copy the settings and paste them to one photo or to all.
- **Colour** — hue, saturation and luminance of eight colour ranges, and tone curves. Save the current settings, preset and LUT as a look of your own and share it as a `.phlook` file.
- **AI denoise** — our own on-device model, under Effects; the result shows when you zoom in and in the export. It runs on the GPU or NPU on Windows and supported Android devices (the button is hidden elsewhere) and on the CPU on Linux and macOS.
- **Masks** — adjust a part of the photo: a person (or only their skin, hair or clothes), the main subject, the subject inside a frame you draw, a radial or linear gradient, or a brush. Add, subtract and intersect them, invert any part or the whole mask, then set exposure, contrast, highlights, shadows, whites, blacks, temperature, tint, vibrance, saturation and sharpness for it. Masks stay on their objects when you crop, rotate or straighten. Both models that find people and subjects run on the device; nothing is sent anywhere.
- **Zoom** — pinch, scroll or double-tap into the photo; what you see is rendered from the full-size file, masks, noise reduction and grain included.
- **Background** — blur, darken or fade what is behind the people in a photo. The on-device model that finds skin also finds the people; nothing is sent anywhere.
- **Palette** — dominant colors from any JPEG or HEIF/HEIC photo, k-means++ in HSL space, auto or fixed color count.
- **Recipe** — auto-detects a Fujifilm JPEG/HEIF's in-camera film simulation recipe straight from the MakerNote (white balance + shift, dynamic range, tone curve, sharpness, grain, color chrome, all of it) and renders it as its own card.
- **Collage** — combine several photos into one card with a single palette pooled across all of them, weighted by area.
- **QR code** — drop a compact QR on any export linking to a page with the shot's camera, lens, exposure and recipe. The card's own text (camera name, lens, or nothing at all) and what the QR encodes are independent — keep the card minimal and let the scan carry the detail.
- **Camera** — browse, save and edit recipes, preview them on a sample photo, and write them into a Fujifilm body's custom slots over USB (Windows and Android).
- One rendering engine, four ways in: Desktop (Windows/Linux/macOS), Android, CLI, and a REST API.

## Screenshots

### Edit: Look → Frame → Export

Look is the first tab: search, filter by All / Fav / Presets / LUTs, and every tile shows your own photo
with that look applied (see the screenshot above).

Frame has the frame type on top. **Border** is a plain mat (style presets or custom thickness, ratio and colour). On a **Card** the palette and camera info go under the photo,
and the card is built from the graded photo, so the palette matches the look. Its options sit in two quiet sections, Style and Content:

![Edit — Card frame, palette taken from the graded photo](screens/edit-frame-card.png)

**Recipe** renders the Fujifilm recipe as a full card (available for photos that carry one, while no Look is applied):

![Edit — Recipe frame, parameter grid from the photo's MakerNote](screens/edit-frame-recipe.png)

**Film** puts the photo on a film edge: sprocket holes, grain, uneven light, dust and rounded frame corners, with the shot data printed the way it is on real stock — shutter, aperture, ISO, focal length, exposure compensation, colour profile and a frame number. Each spot on the edge (top, bottom, the sides, between the sprocket holes) holds one short value, so the edge never turns into a block of text. Ten ready-made edges (Camera LED, Grey strip, Dark strip, Cine amber, Amber negative, Golden negative, Olive negative, Slide strip, Roll 120, Expired roll) and your own, saved by name:

![Film frames — three edges on the same photo](screens/film-frames.jpg)

Nothing on the edge is made up. The name is the **Look** you applied (LUT or preset) or, without one, the film simulation read from a Fujifilm photo; if there is neither, that spot stays empty. The frame number is the one you type (or step with − / +), else the digits of the file name (`DSCF6601.JPG` → 6601), else the EXIF image number. "Film feel", "Dust" and "Corners" control how worn the edge looks, and the photo itself is never resampled — only its four corners are trimmed.

Export picks the format and size and saves where you tell it:

![Edit — Export tab](screens/edit-export.png)

### Collage

Check several photos into a tray, generate one palette pooled across all of them (weighted by displayed area),
with EXIF taken from the first photo:

![Collage mode with a photo tray and palette settings](screens/collage-mobile.jpg)

<p>
  <img src="screens/collage-mobile.jpg" width="39%" alt="Mobile collage output — five photos, pooled palette, EXIF strip" />
</p>

### Camera

Recipes from your photos, your saved ones, or a bundled set of community recipes (settings only, with the author's name and a link
back to the source). Without a camera you can still browse them, with an approximate preview on a sample photo:

![Camera mode without a camera — recipe library and approximate preview](screens/camera-library.png)

Connect a Fujifilm body over USB and its custom slots appear on the right. The slot is saved to a restore point first,
every setting is read back after writing, and a slot that already has a name is never replaced without confirmation:

![Camera mode with an X-T5 connected — write the recipe into a slot](screens/camera-connected.png)

## Recipe card, minimal — with a QR carrying the rest

Recipe mode with the text plates turned off and just a QR code below the photo: camera
and lens as a two-line caption, the full recipe one scan away.

<p>
  <img src="screens/DSCF6601_recipe.jpg" width="49%" alt="Recipe export, text plates off, QR code with camera and lens caption" />
  <img src="screens/DSCF6964_recipe.jpg" width="49%" alt="Recipe export, text plates off, QR code with camera and lens caption, second example" />
</p>

## Exported cards

Generated palettes — portrait and landscape layouts, with and without hex labels:

<p>
  <img src="screens/palette-portrait.jpg" width="49%" alt="Portrait palette with hex labels" />
  <img src="screens/palette-vivid.jpg" width="49%" alt="Portrait palette, vivid colors" />
</p>
<p>
  <img src="screens/palette-landscape.jpg" width="49%" alt="Landscape palette with hex labels" />
  <img src="screens/palette-no-hex.jpg" width="49%" alt="Landscape palette without hex labels" />
</p>
<p>
  <img src="screens/palette-seagulls.jpg" width="49%" alt="Landscape palette, three-color auto count" />
  <img src="screens/photo_2026-09-23_23-17-17.jpg" width="49%" alt="Exported recipe card for a Fujifilm Provia/Standard shot" />
</p>

## Releases

Releases are tagged `vX.Y.Z` (semantic versioning) and each one bundles all four platforms —
`PhSpectre-X.Y.Z-windows-x64.zip`, `PhSpectre-X.Y.Z-linux-x64.tar.gz`,
`PhSpectre-X.Y.Z-macos-arm64.zip` (a proper `.app` bundle), `PhSpectre-X.Y.Z-android.apk` — with an auto-generated
changelog. Grab the latest from the
[Releases page](https://github.com/CreateLab/PhSpectre/releases/latest).

The desktop apps and the GitHub Android APK check for a newer release on startup (once a day at most) and show a small,
dismissible notice when one's available — no auto-download/auto-install, it just links to
the release page. The Google Play build skips this check and has no network permission.

Every commit to `master` still gets a plain build-and-test check on all four platforms
(no version, no release) via the Build/Test workflows above — those aren't installable
releases, just CI signal.

**Cutting a release** (maintainers): `git tag vX.Y.Z && git push origin vX.Y.Z` — CI builds,
versions, and publishes the release automatically.

### Google Play build (local, not CI)

The Play AAB is built on a maintainer's machine so the upload keystore never leaves it; CI only produces the
GitHub APKs. One-time setup: create an upload key (`keytool -genkeypair -v -keystore phspectre-upload.jks
-alias upload -keyalg RSA -keysize 2048 -validity 10000`), keep it **outside the repo** with two backups, and copy
`scripts/play-signing.local.example.ps1` to `scripts/play-signing.local.ps1` (git-ignored) with its path and passwords.
Then:

```powershell
.\scripts\build-play-aab.ps1 -VersionCode 24      # versionCode must be higher than the last upload
```

It builds with `-p:PlayStoreBuild=true` (no INTERNET permission, no GitHub update check) and prints the signed
`.aab` path. Full release steps: `docs/release-android.md`. Store texts and graphics are in `docs/store-listing/`,
Play Console answers in `docs/play-console-answers.md`; the privacy policy is `docs/privacy-policy.md`; the launcher
icon is generated by `scripts/gen-icon.py`.

## Desktop App

Cross-platform GUI built with Avalonia (Windows, Linux, macOS; the same UI runs on Android).
Open a folder or a single photo, pick a look, frame it and export.

**Edit** is the main screen: the photo in the centre with a *Before* toggle (hold `\`), the film strip of your
photos underneath, and one inspector on the right with three tabs.

- **Look** — Amount slider, the active preset and LUT (each can be switched off or removed), search, and the
  library of looks grouped by category. Presets are `.xmp` files; basic tone, colour, HSL, tone curves,
  sharpening, noise reduction, grain and vignette settings are applied, and anything the engine can't reproduce
  (for example Texture, Clarity, Dehaze) is listed under the preset as *Not applied*. LUTs are `.cube` files.
  The bundled looks are read-only; your imports can be renamed, favourited, categorised and deleted.
- **Frame** — None, Border, Card, Recipe or Film. Card is built from the graded photo and carries the palette, the camera
  info plate and an optional QR code (details below). Film draws a film edge with sprocket holes and the shot data around the
  graded photo; pick an edge, choose what is printed in each spot and how worn it looks, and save your own.
- **Export** — format, size and destination. For a card the same tab holds the card's size presets.

**Collage mode** (desktop and Android) checks several photos into a tray and renders one
card from all of them: photos are laid out into a single image with a configurable gutter,
and the palette is pooled across the source photos — weighted by how much area each one
occupies — so the gutter itself never affects the result. EXIF metadata is read from the
first photo in the tray.

**Film Recipe card** auto-detects the in-camera film simulation recipe from a Fujifilm
JPEG or HEIF/HEIC photo's MakerNote — film simulation, white balance (+ R/B shift), dynamic
range, highlight/shadow tone, color, sharpness, noise reduction, clarity, grain effect, and
color chrome/color chrome blue — and renders it as a standalone shareable card, badged
`Auto · Fuji`. Manual entry (and a `Custom` badge) is available for non-Fuji photos or to
override a detected recipe. Recipe detection currently supports Fujifilm cameras only. The
recipe card itself can be hidden (`Show recipe card`) independently of the QR code below —
useful once the QR is doing the job of carrying the data instead. A recipe card is made from the original photo,
so it isn't offered while a Look is applied.

**QR code** (desktop and Android) adds a QR block right under the photo, before any text
plates, on any card. Three settings, each independent of the others:

- **Caption** — what's printed beside the QR itself: nothing, camera name only, or camera
  + lens as two lines. Doesn't change what's encoded inside the code.
- **Content source** — a generated link to a data-viewer page carrying the shot's info at
  one of five presets (from `Recipe only` up to `Camera + Lens + Photo info + Recipe`), or
  a custom URL of your own (a Telegram post, a portfolio page, anything).
- **Include note** — layers a short free-text note onto whichever preset is selected.

The payload is bit-packed (not JSON) so even the fullest preset stays a version 6–7 QR at
error-correction level M — legible at normal export sizes without dominating the card.

Self-contained — no .NET runtime required on the target machine.

### Recipe library and Send to camera (experimental)

- **Camera** is a mode next to Edit and Collage (it appears once the feature is on: the *Camera* button in the top bar, or *Write recipes to camera…* in Edit → Export). Left: where the
  recipe comes from, *This photo* (picked for you), *Saved* (the star keeps any recipe) or *Popular* (a bundled set of
  community recipes: settings only, with the author's name and a link back to the source), with search, chips and
  groups by film simulation. Middle: the recipe in full. Right: the camera and its slots, **Write to slot**,
  **Read slot into the app** (saved to *Saved*) and the restore points. The top bar shows the camera status.
  **Send to camera** (Frame → Content → Recipe) opens the mode with this photo's recipe (or the setup dialog while the feature is off).
  It writes the current recipe into a custom slot (C1–C7) of a connected Fujifilm body
  over USB: Windows (stock driver, no Zadig) and Android (USB host / OTG). Off until you press *Turn on* in the setup dialog.
  Camera USB mode must be **USB RAW CONV./BACKUP RESTORE**.
- Safety: the slot is saved to a restore point (`Pictures/PhSpectre/restore`) before anything is written,
  every setting is read back from the camera, any mismatch rolls the slot back, and a slot that already
  has a name is never replaced without confirmation. Settings the body cannot store are listed before
  writing, never approximated.
- Verified on real hardware: X-T5 (7 slots) and X-M5 (4 slots). Other models can be read, but writing
  stays disabled until their encodings are checked; the oldest ones show manual steps instead.
- Fujifilm states that connecting with non-licensed software can void the limited warranty.

### Keyboard shortcuts

| Key | Action |
|---|---|
| `↑` / `↓` | Navigate file list |
| `Ctrl+S` | Export the current photo |
| Hold `\` | Show the original (Before) |
| Mouse wheel, double click | Zoom at the pointer, switch between fit and 100% |
| `[` / `]` | Brush size (Masks) |
| Hold `Alt` | Erase with the brush (Masks) |
| Hold `Space` or middle button | Move the picture while a mask tool is active |

## CLI

```bash
dotnet run --project PhSpectre.CLI -- <image.jpg> [options]
```

### Options

| Flag | Default | Description |
|---|---|---|
| `--colors <n>` | auto | Number of palette colors (1–32). Auto uses elbow method (k=3–8). |
| `--no-hex` | — | Hide hex labels on swatches |
| `--theme dark\|light` | `dark` | Dark (`#111111`) or light (`#F5F5F5`) panel background |
| `--no-meta` | — | Suppress EXIF metadata strip |
| `--meta-short` | — | One line: camera · focal · aperture · shutter · ISO |
| `--meta-detail` | — | Two lines: camera+lens / focal+params+date |
| `--meta-full` | — | Three lines: detail + S/N, WB, exposure program, EV |
| `--meta-overlay` | — | Overlay style (semi-transparent) instead of film-strip bar |

Default metadata verbosity (no flag): camera + lens name.

### Examples

```bash
# Auto palette, dark theme, default metadata
dotnet run --project PhSpectre.CLI -- photo.jpg

# 6 colors, light theme, full metadata
dotnet run --project PhSpectre.CLI -- photo.jpg --colors 6 --theme light --meta-full

# Swatches only, no metadata, no hex labels
dotnet run --project PhSpectre.CLI -- photo.jpg --no-meta --no-hex
```

Output is saved as `<original-name>_palette.png` next to the source file. Hex codes and percentages are printed to stdout.

## API

### Run locally

```bash
dotnet run --project PhSpectre.API
# Swagger UI: http://localhost:5000/swagger
```

### Run with Docker

```bash
docker compose up --build
# Swagger UI: http://localhost:8080/swagger
```

### POST /api/palette

```
POST /api/palette
Content-Type: multipart/form-data
```

| Field | Type | Required | Description |
|---|---|---|---|
| `file` | JPEG or HEIF/HEIC file | yes | Source photo (`.jpg` / `.jpeg` / `.heif` / `.heic` / `.hif`) |
| `colors` | int | no | Palette size 1–32. Omit for auto. |
| `theme` | `dark` \| `light` | no | Panel background. Default: `dark`. |

Returns the palette PNG as `application/octet-stream`.

```bash
curl -X POST http://localhost:8080/api/palette \
  -F "file=@photo.jpg" \
  -F "colors=6" \
  -F "theme=light" \
  --output palette.png
```

**Rate limit:** 10 requests per minute per IP. Exceeding returns `429 Too Many Requests`.

## Layout

- **Portrait** (height > width): swatches panel on the right, metadata strip below the photo
- **Landscape** (width ≥ height): metadata strip between photo and swatch panel at the bottom

## How it works

1. **Sampling** — resizes the image to 150×150 for fast processing
2. **Clustering** — k-means++ in HSL space with circular hue distance; automatic k via the elbow method if `--colors` is not set
3. **Rendering** — composites the original photo (full resolution, auto-oriented) with the palette panel, recipe card, and/or QR block using SixLabors.ImageSharp

## Requirements

- .NET 10 SDK (only to build from source)
- Docker (optional, for containerised API)
- Supports JPEG (`.jpg` / `.jpeg`) and HEIF/HEIC (`.heif` / `.heic` / `.hif`) input on Desktop,
  CLI, and API. Android currently accepts JPEG only — on-device HEIF decoding wasn't reliable
  enough to enable yet.
