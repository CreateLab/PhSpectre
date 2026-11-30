# Signed AAB for Google Play: .\scripts\build-play-aab.ps1 -VersionCode N
# Keystore: scripts\play-signing.local.ps1 or PHSPECTRE_KEYSTORE, _KEYSTORE_PASS, _KEY_ALIAS, _KEY_PASS.
param(
    [Parameter(Mandatory)][int]$VersionCode,
    [string]$DisplayVersion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$local = Join-Path $PSScriptRoot 'play-signing.local.ps1'
if (Test-Path $local) { . $local }

foreach ($v in 'PHSPECTRE_KEYSTORE','PHSPECTRE_KEYSTORE_PASS','PHSPECTRE_KEY_ALIAS','PHSPECTRE_KEY_PASS') {
    if (-not (Get-Item "env:$v" -ErrorAction SilentlyContinue)) { throw "Missing $v (set env var or scripts\play-signing.local.ps1)" }
}

$dotnetArgs = @(
    'publish', "$root\PhSpectre.Android\PhSpectre.Android.csproj", '-c', 'Release',
    '-p:PlayStoreBuild=true', '-p:AndroidPackageFormat=aab',
    "-p:ApplicationVersion=$VersionCode",
    '-p:AndroidKeyStore=true',
    "-p:AndroidSigningKeyStore=$env:PHSPECTRE_KEYSTORE",
    "-p:AndroidSigningStorePass=env:PHSPECTRE_KEYSTORE_PASS",
    "-p:AndroidSigningKeyAlias=$env:PHSPECTRE_KEY_ALIAS",
    "-p:AndroidSigningKeyPass=env:PHSPECTRE_KEY_PASS"
)
if (-not $DisplayVersion) {
    $csproj = [xml](Get-Content "$root\PhSpectre.Android\PhSpectre.Android.csproj")
    $DisplayVersion = ($csproj.Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1)
}
$dotnetArgs += "-p:ApplicationDisplayVersion=$DisplayVersion"
$dotnetArgs += "-p:InformationalVersion=$DisplayVersion"
dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
$merged = Get-ChildItem "$root\PhSpectre.Android\obj\Release" -Recurse -Filter AndroidManifest.xml |
    Where-Object { $_.Directory.Name -eq 'android' } | Select-Object -First 1
if (-not $merged) { throw "Merged AndroidManifest.xml not found; cannot check the permissions" }
$network = Select-String -Path $merged.FullName -Pattern 'android\.permission\.(INTERNET|ACCESS_NETWORK_STATE)|TelemetryInitializer'
if ($network) { throw "The Play build must not use the network:`n$($network.Line -join "`n")" }
$bundle = Get-ChildItem "$root\PhSpectre.Android\bin\Release" -Recurse -Filter *-Signed.aab | Select-Object -ExpandProperty FullName
$bundle | ForEach-Object { & (Join-Path $PSScriptRoot 'check-android-package.ps1') $_ }
$bundle
