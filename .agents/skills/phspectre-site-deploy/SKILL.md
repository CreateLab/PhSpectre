---
name: phspectre-site-deploy
description: Edit the PhSpectre one-page landing site in site/. Use when changing landing copy, images or download buttons.
---

# Landing site

Static files in `site/` (index.html, style.css, main.js, img/). EN and RU in one file via `<span lang>`; language from localStorage, then `navigator.language`. No backend, no external fonts.

## Copy rules

- Android first but equal to the other platforms; never name Lightroom.
- Lead with AI denoise, masks, MCP; the rest short under "Ещё".
- No slop: no "photos never leave the device", no explaining obvious words, no "originals untouched", no overly long sentences.
- Source code link only in the footer, Issues last; no Download button in the header.

## Downloads

Four buttons (Android, Windows, macOS arm64, Linux). `main.js` asks the GitHub releases API for the latest release and swaps in direct asset URLs (cached 1 h in localStorage); the static fallback is the releases page. Asset names carry the version, so `releases/latest/download/<name>` does not work. When Android moves to Google Play change that one link and drop `android` from `SUFFIX`.

## Deploy

Hosting details are not stored in the repository. Deployment is a manual step by the maintainer; do not deploy or touch any server without explicit approval and the target given in the request.
