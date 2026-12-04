# Usage: check-android-package.ps1 <apk or aab>
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $Package).Path)
try { $names = $zip.Entries.FullName -replace '^base/', '' } finally { $zip.Dispose() }

$required = @(
    'assets/denoiser.onnx', 'assets/licenses/qualcomm/LICENSE.pdf', 'assets/licenses/qualcomm/NOTICE.txt',
    'lib/arm64-v8a/libonnxruntime_std.so', 'lib/arm64-v8a/libonnxruntime_qnn.so',
    'lib/arm64-v8a/libQnnGpu.so', 'lib/arm64-v8a/libQnnSystem.so', 'lib/x86_64/libonnxruntime_std.so',
    'lib/arm64-v8a/libphraw.so', 'lib/x86_64/libphraw.so')
$missing = $required | Where-Object { $names -notcontains $_ }
if ($missing) { throw "Missing from ${Package}:`n$($missing -join "`n")" }
# .NET Android would load a file with the plain name and ignore the choice made at start-up.
$plain = $names | Where-Object { $_ -like '*/libonnxruntime.so' }
if ($plain) { throw "${Package} must not contain:`n$($plain -join "`n")" }
Write-Host "AI denoiser files are in place: $Package"
