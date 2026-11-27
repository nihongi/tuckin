# Builds the Microsoft Store package: dist\TuckIn-<version>-x64.msix
#
#   powershell -ExecutionPolicy Bypass -File tools\Build-Msix.ps1
#
# The version comes from <Version> in src\TuckIn\TuckIn.csproj (0.1.0 → package 0.1.0.0).
# Needs the .NET 10 SDK and the Windows 10/11 SDK (makeappx.exe, makepri.exe).
# The package is not signed: the Microsoft Store signs it after certification.

param([string]$SdkBin = "")
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $root "src\TuckIn\TuckIn.csproj"
[xml]$proj = Get-Content $csproj -Encoding UTF8
$version = $proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $csproj" }
$packageVersion = "$version.0"

if (-not $SdkBin) {
    $SdkBin = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 | ForEach-Object { $_.DirectoryName }
}
if (-not $SdkBin) { throw "makeappx.exe not found; install the Windows SDK or pass -SdkBin" }
$makeappx = Join-Path $SdkBin "makeappx.exe"
$makepri = Join-Path $SdkBin "makepri.exe"

$work = Join-Path $root "obj\msix"
$layout = Join-Path $work "layout"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $layout | Out-Null

Write-Host "Publishing TuckIn $version ..."
# Self-contained but not single-file: the package itself is compressed.
dotnet publish $csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $layout -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Get-ChildItem $layout -Filter *.pdb | Remove-Item

Copy-Item (Join-Path $root "assets\msix") (Join-Path $layout "Assets") -Recurse
$manifest = (Get-Content (Join-Path $root "packaging\AppxManifest.xml") -Raw -Encoding UTF8).Replace("{VERSION}", $packageVersion)
[IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest, (New-Object Text.UTF8Encoding $false))

# resources.pri lets Windows pick the right size of each logo (scale-* and targetsize-* files).
# It is built from a copy that holds only Assets and the manifest, so the .NET files (and their
# language folders) are not taken for resources, while the names keep their "Assets/" prefix
# as the manifest refers to them.
$priRoot = Join-Path $work "pri"
New-Item -ItemType Directory -Force $priRoot | Out-Null
Copy-Item (Join-Path $layout "Assets") (Join-Path $priRoot "Assets") -Recurse
Copy-Item (Join-Path $layout "AppxManifest.xml") $priRoot
$priconfig = Join-Path $work "priconfig.xml"
& $makepri createconfig /cf $priconfig /dq ja-JP_en-US /pv 10.0.0 /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed" }
& $makepri new /pr $priRoot /cf $priconfig /mn (Join-Path $priRoot "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw "makepri new failed" }

$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$msix = Join-Path $dist "TuckIn-$version-x64.msix"
Write-Host "Packing $msix ..."
$out = & $makeappx pack /d $layout /p $msix /o 2>&1
if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "makeappx pack failed" }

$size = [math]::Round((Get-Item $msix).Length / 1MB, 1)
Write-Host "Wrote $msix ($size MB, package version $packageVersion)"
