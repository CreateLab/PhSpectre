---
name: phspectre-conventions
description: PhSpectre working conventions and user preferences. Use when writing or reviewing code in this repo, planning a larger change, or deciding how much to test.
---

# PhSpectre conventions

## Code

- No explanatory or XML-doc comments, no AI-style filler. Keep a one-line comment only for a trap that is easy to fall into (ordering rule, platform quirk, licence).
- No debug hooks, timing logs or unused members left behind.
- New UI strings: see phspectre-localization.
- Core first: logic in `PhSpectre/` (or the feature library), UI in `PhSpectre.Avalonia`, hosts in Desktop/Android.
- Geometry (`GeometryMap`/`GeometryPlan`) is wired into masks, zoom tiles, histogram and compare; new geometry-like effects go in as source-level stages (like `LensWarp`).

## Process

- Work in big blocks: implement a whole group, build and test once per group, one acceptance run at the end. No per-item benchmarks or device runs mid-way.
- The final report says what was and was not verified.
- `dotnet build PhSpectre.sln` fails with MSB3021 when PhSpectre.Desktop is running (locked dlls): build `PhSpectre.Avalonia.csproj` alone or close the app.
- Check the app size budget (about 100 MB APK) before adding a runtime or model.
- Do not re-raise findings the maintainers already dismissed; do not build dropped items (WebP, AVIF, soft proofing, tethering, HDR/panorama) unprompted.

## Feature rules

- Film frame edge prints only real data: applied Look name, else the photo's Fuji film simulation, else blank. Never an invented film stock name.
- Look/preset names are our own evocative ones; no game/movie trademarks.
- Camera recipe writing: encoder stays strict (skip and report, never approximate); new bodies start read-only; never overwrite a named slot without `AllowOverwrite`.
- Landing and store copy: no slop, no "photos never leave the device", no explaining obvious words, never name Lightroom.
