---
name: phspectre-release
description: Prepare a PhSpectre release, version bump, Google Play AAB or GitHub release. Use when the maintainer says release, bump version, build AAB, tag, or publish.
---

# PhSpectre release

Details live in `docs/release-android.md`; read it first.

## Steps

1. Do the work in big blocks, run the full test suite once (`dotnet test PhSpectre.sln`), then the acceptance run on desktop and a device (see phspectre-android-device-test). Do not test every small change.
2. Bump `ApplicationDisplayVersion` and `ApplicationVersion` (Android code) in `PhSpectre.Android/PhSpectre.Android.csproj`; grep for the old version number elsewhere (docs, site, release notes).
3. Commit as `Release X.Y.Z: <short summary>`.
4. Play AAB: `.\scripts\build-play-aab.ps1 -VersionCode <n>`. The code must be strictly higher than the last Play upload. It sets `PlayStoreBuild=true` (no INTERNET permission, update check off) and fails if the merged manifest asks for the network.
5. After dependency updates re-check the AAB: 16 KB alignment of `.so` files and the merged manifest.
6. Tag `vX.Y.Z`; GitHub release workflow builds all four platforms.

## Rules

- Never commit `*.jks`, `*.keystore`, passwords or `scripts/play-signing.local.ps1`.
- Do not push, tag, upload or publish a release without explicit maintainer approval.
- Do not update `SixLabors.ImageSharp` (stays at 3.1.12) despite NuGet warnings, unless Google Play forces it.
- GitHub APKs are debug-signed with a different key each CI run, so they cannot update in place; mention it if update complaints come up.
- Qualcomm libraries ship only inside the app with their notices.
