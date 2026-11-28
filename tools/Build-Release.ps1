# Builds the files of a GitHub release:
#   dist\TuckIn-<version>-setup.exe      the installer (updates itself from within TuckIn)
#   dist\TuckIn-<version>-portable.exe   the portable version (settings in "TuckIn Data" next to it)
#
#   powershell -ExecutionPolicy Bypass -File tools\Build-Release.ps1
#
# The version comes from <Version> in src\TuckIn\TuckIn.csproj. Both are self-contained (.NET included).
# Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
# The Microsoft Store package is built separately by tools\Build-Msix.ps1.

param([string]$Iscc = "")
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $root "src\TuckIn\TuckIn.csproj"
[xml]$proj = Get-Content $csproj -Encoding UTF8
$version = $proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $csproj" }

if (-not $Iscc) {
    $Iscc = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw "ISCC.exe not found; install Inno Setup 6 or pass -Iscc" }

$work = Join-Path $root "obj\release"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $dist | Out-Null

# Each kind is built on its own (with its own intermediate folder), so the kind recorded in the
# exe (see Distribution.cs) cannot be left over from the other build.
function Publish($kind, $compress) {
    $out = Join-Path $work $kind
    Write-Host "Publishing TuckIn $version ($kind) ..."
    # Out-Host: what dotnet prints (such as warnings) must not become part of the function's result.
    dotnet publish $csproj -c Release -r win-x64 --self-contained true -nologo -v q `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=$compress `
        -p:TuckInDistribution=$kind -p:IntermediateOutputPath="$work\obj-$kind\" -o $out | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish ($kind) failed" }
    return (Join-Path $out "TuckIn.exe")
}

# The portable exe is compressed (about 50 MB). The installed exe is not: the installer compresses
# it, and an uncompressed exe starts a little faster.
$portableExe = Publish "portable" "true"
$installedExe = Publish "installer" "false"

$portable = Join-Path $dist "TuckIn-$version-portable.exe"
Copy-Item $portableExe $portable -Force

Write-Host "Building the installer ..."
# Built under obj and then copied: writing the icon into a new exe in dist failed once with
# "EndUpdateResource failed" (a virus scanner opening the new file).
$setupDir = Join-Path $work "setup"
& $Iscc /Q "/DAppVersion=$version" "/DSourceExe=$installedExe" "/O$setupDir" (Join-Path $root "packaging\TuckIn.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
$setup = Join-Path $dist "TuckIn-$version-setup.exe"
Copy-Item (Join-Path $setupDir "TuckIn-$version-setup.exe") $setup -Force

foreach ($file in @($setup, $portable)) {
    $item = Get-Item $file
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ("{0}  {1:N0} bytes  SHA-256 {2}" -f $item.Name, $item.Length, $hash)
}
