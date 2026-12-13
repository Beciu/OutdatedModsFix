# Builds OutdatedModsFix.dll and the Thunderstore zip.
# -Core: a BepInEx\core folder (for Mono.Cecil.dll and BepInEx.dll), e.g. from any r2modman R.E.P.O. profile.
param([Parameter(Mandatory)] [string]$Core)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force "$root\package\patchers" | Out-Null

& $csc /nologo /target:library /optimize+ "/out:$root\package\patchers\OutdatedModsFix.dll" `
  "/r:$Core\Mono.Cecil.dll" "/r:$Core\BepInEx.dll" /r:System.Core.dll "$root\src\OutdatedModsFix.cs"
if ($LASTEXITCODE) { throw "compile failed" }

# zip with forward slashes so it unpacks correctly on Linux too
$version = (Get-Content "$root\package\manifest.json" -Raw | ConvertFrom-Json).version_number
$zip = "$root\OutdatedModsFix-$version.zip"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $zip) { Remove-Item $zip }
$z = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
  Get-ChildItem "$root\package" -Recurse -File | ForEach-Object {
    $name = $_.FullName.Substring("$root\package\".Length).Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $_.FullName, $name)
  }
} finally { $z.Dispose() }
"Built $zip"
