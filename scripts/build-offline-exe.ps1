<#
.SYNOPSIS
    Builds ONE single offline self-extracting Windows .exe (dist\JavaFarmer.exe) containing:
      - The Farmer Was Replaced game files
      - BepInEx 5.4.23.6 (SHA-256 verified)
      - Compiled JavaFarmer mod (JavaFarmer.Plugin.dll + JavaFarmer.Compiler.dll + content/)
      - Portable Visual Studio Code + ALL 14 official language extensions
      - Portable RStudio Desktop + Portable R + tidyverse (plus DBI, RSQLite, jsonlite, languageserver)
      - Portable Beekeeper Studio (Windows x64)
.PARAMETER GameDir
    Path to your "The Farmer Was Replaced" game installation directory.
.PARAMETER OutputExe
    Output path for the single offline .exe (defaults to dist\JavaFarmer.exe).
.PARAMETER StudiosDir
    Reuse an existing portable studios/ directory instead of downloading again.
.PARAMETER SkipBuild
    Skip dotnet build if dist\JavaFarmer\BepInEx\plugins\JavaFarmer\JavaFarmer.Plugin.dll already exists.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$GameDir = "",
    [string]$OutputExe = "",
    [string]$StudiosDir = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$LauncherDir = Join-Path $Root "src\JavaFarmer.Launcher"
$DistDir = Join-Path $Root "dist"
if ([string]::IsNullOrWhiteSpace($OutputExe)) {
    $OutputExe = Join-Path $DistDir "JavaFarmer.exe"
}

# Locate game folder automatically if not specified
if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $candidates = @(
        $Root,
        "C:\Program Files (x86)\Steam\steamapps\common\The Farmer Was Replaced",
        "C:\Program Files\Steam\steamapps\common\The Farmer Was Replaced"
    )
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c "TheFarmerWasReplaced.exe")) {
            $GameDir = $c
            break
        }
    }
}
if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path (Join-Path $GameDir "TheFarmerWasReplaced.exe"))) {
    throw "Could not locate TheFarmerWasReplaced.exe. Pass -GameDir 'C:\path\to\The Farmer Was Replaced'."
}

$Csproj = Join-Path $Root "src\JavaFarmer.Plugin\JavaFarmer.Plugin.csproj"
$VersionMatch = Select-String -Path $Csproj -Pattern '<Version>(.*?)</Version>' | Select-Object -First 1
$Version = if ($VersionMatch) { $VersionMatch.Matches[0].Groups[1].Value } else { "1.0.0" }

# 1. Provision portable VS Code (+14 extensions), RStudio Desktop, portable R + tidyverse, and Beekeeper Studio (x64)
if ([string]::IsNullOrWhiteSpace($StudiosDir)) {
    $StudiosDir = Join-Path $Root "studios"
}
Write-Host "==> Step 1/5: Preparing offline portable studios (VS Code + 14 ext, RStudio, R + tidyverse, Beekeeper x64)..." -ForegroundColor Cyan
& (Join-Path $Root "scripts\setup-studios.ps1") -TargetDir $StudiosDir -ForcePortableRStudio
if (-not (Test-Path (Join-Path $StudiosDir "vscode\Code.exe"))) { throw "Portable VS Code missing in $StudiosDir\vscode" }
if (-not (Test-Path (Join-Path $StudiosDir "python\python.exe"))) { throw "Portable Python missing in $StudiosDir\python" }
if (-not (Test-Path (Join-Path $StudiosDir "uv\uv.exe"))) { throw "Portable uv missing in $StudiosDir\uv" }
if (-not ((Test-Path (Join-Path $StudiosDir "rstudio\rstudio.exe")) -or (Test-Path (Join-Path $StudiosDir "rstudio\bin\rstudio.exe")))) { throw "Portable RStudio missing in $StudiosDir\rstudio" }
if (-not ((Test-Path (Join-Path $StudiosDir "r\bin\x64\Rterm.exe")) -or (Test-Path (Join-Path $StudiosDir "r\bin\x64\R.exe")) -or (Test-Path (Join-Path $StudiosDir "r\bin\R.exe")))) { throw "Portable R runtime missing in $StudiosDir\r" }
if (-not (Get-ChildItem -Path (Join-Path $StudiosDir "vscode-extensions") -Directory -Filter "reditorsupport.r-syntax-*" -ErrorAction SilentlyContinue)) { throw "REditorSupport.r-syntax extension missing in $StudiosDir\vscode-extensions" }
$BkExe = Get-ChildItem -Path (Join-Path $StudiosDir "beekeeper") -Filter "*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $BkExe) { throw "Portable Beekeeper Studio missing in $StudiosDir\beekeeper" }
$BkBytes = [System.IO.File]::ReadAllBytes($BkExe.FullName)
$BkPeOff = if ($BkBytes.Length -ge 64 -and $BkBytes[0] -eq 0x4D -and $BkBytes[1] -eq 0x5A) { [BitConverter]::ToInt32($BkBytes, 0x3C) } else { -1 }
$BkMachine = if ($BkPeOff -ge 0 -and ($BkPeOff + 6) -le $BkBytes.Length) { [BitConverter]::ToUInt16($BkBytes, $BkPeOff + 4) } else { 0 }
if ($BkMachine -ne 0x8664) { throw "Beekeeper Studio at $($BkExe.FullName) is not Windows x64 (PE machine 0x$($BkMachine.ToString('X4')))." }

# 2. Build JavaFarmer C# mod in Release mode
$PluginOut = Join-Path $Root "src\JavaFarmer.Plugin\bin\Release\netstandard2.1"
$BuiltPluginDll = Join-Path $PluginOut "JavaFarmer.Plugin.dll"
if (-not $SkipBuild) {
    Write-Host "==> Step 2/5: Building JavaFarmer $Version (Release)..." -ForegroundColor Cyan
    $gameDirProp = $GameDir.TrimEnd('\', '/') + "\"
    & dotnet build $Csproj -c Release --nologo "-p:GameDir=$gameDirProp"
}
if (-not (Test-Path $BuiltPluginDll)) {
    throw "Compiled plugin DLL missing at $BuiltPluginDll. Ensure .NET SDK is installed and -GameDir contains Managed DLLs."
}

# 3. Stage fresh game copy + official BepInEx 5.4.23.6 + JavaFarmer + portable studios/
$Work = Join-Path $env:TEMP ("javafarmer-offline-exe-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$Stage = Join-Path $Work "game"
New-Item -ItemType Directory -Force -Path $Stage | Out-Null

try {
    Write-Host "==> Step 3/5: Staging game files, BepInEx 5.4.23.6, JavaFarmer mod, and portable studios..." -ForegroundColor Cyan
    $GameFiles = @(
        "TheFarmerWasReplaced.exe",
        "UnityPlayer.dll",
        "UnityCrashHandler64.exe",
        "TheFarmerWasReplaced_Data",
        "MonoBleedingEdge",
        "D3D12"
    )
    foreach ($item in $GameFiles) {
        $src = Join-Path $GameDir $item
        if (-not (Test-Path $src)) {
            throw "Required game file/folder not found: $src"
        }
        Copy-Item -Path $src -Destination (Join-Path $Stage $item) -Recurse -Force
    }

    # Download & verify BepInEx 5.4.23.6
    $BepVersion = "5.4.23.6"
    $BepUrl = "https://github.com/BepInEx/BepInEx/releases/download/v$BepVersion/BepInEx_win_x64_$BepVersion.zip"
    $BepSha = "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755"
    $BepZip = Join-Path $Work "bepinex.zip"
    Write-Host "    Downloading BepInEx $BepVersion..."
    Invoke-WebRequest -Uri $BepUrl -OutFile $BepZip
    $ActualSha = (Get-FileHash -Path $BepZip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($ActualSha -ne $BepSha) {
        throw "BepInEx SHA-256 checksum mismatch: expected $BepSha, got $ActualSha"
    }
    Expand-Archive -Path $BepZip -DestinationPath $Stage -Force

    # Copy JavaFarmer plugin + docs + setup script + full portable studios/
    $PluginStage = Join-Path $Stage "BepInEx\plugins\JavaFarmer"
    New-Item -ItemType Directory -Force -Path $PluginStage | Out-Null
    Copy-Item -Path (Join-Path $PluginOut "JavaFarmer.Plugin.dll") -Destination $PluginStage -Force
    Copy-Item -Path (Join-Path $PluginOut "JavaFarmer.Compiler.dll") -Destination $PluginStage -Force
    if (Test-Path (Join-Path $Root "content")) {
        Copy-Item -Path (Join-Path $Root "content") -Destination (Join-Path $PluginStage "content") -Recurse -Force
    }
    Copy-Item -Path (Join-Path $Root "scripts\setup-studios.ps1") -Destination (Join-Path $PluginStage "setup-studios.ps1") -Force
    if (Test-Path (Join-Path $Root "scripts\prewarm-studios-ram.ps1")) {
        Copy-Item -Path (Join-Path $Root "scripts\prewarm-studios-ram.ps1") -Destination (Join-Path $PluginStage "prewarm-studios-ram.ps1") -Force
    }
    Write-Host "    Copying portable studios/ (VS Code + 14 ext, RStudio, R + tidyverse, Beekeeper x64) into single-exe stage..."
    Copy-Item -Path $StudiosDir -Destination (Join-Path $PluginStage "studios") -Recurse -Force

    # 4. Pack everything into ONE single Windows .exe using Go launcher + jfpack
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputExe) | Out-Null
    $GoCmd = Get-Command go -ErrorAction SilentlyContinue
    if ($GoCmd) {
        Write-Host "==> Step 4/5: Building self-extracting Go launcher (windows/amd64)..." -ForegroundColor Cyan
        $LauncherExe = Join-Path $Work "launcher.exe"
        Push-Location $LauncherDir
        try {
            $env:CGO_ENABLED = "0"
            $env:GOOS = "windows"
            $env:GOARCH = "amd64"
            & go build -trimpath -buildvcs=false -ldflags "-s -w -H=windowsgui -buildid=" -o $LauncherExe .
            Write-Host "==> Step 5/5: Packing EVERYTHING into ONE single offline .exe ($OutputExe)..." -ForegroundColor Cyan
            Remove-Item Env:GOOS -ErrorAction SilentlyContinue
            Remove-Item Env:GOARCH -ErrorAction SilentlyContinue
            & go run ./cmd/jfpack -stage $Stage -launcher $LauncherExe -out $OutputExe -release $Version -mtime 1577836800
        } finally {
            Pop-Location
        }
    } else {
        # Pure 7-Zip SFX fallback if Go is not installed on the packaging machine
        $SevenZip = @("C:\Program Files\7-Zip\7z.exe", "C:\Program Files (x86)\7-Zip\7z.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $SevenZip) {
            throw "Neither Go (>= 1.23) nor 7-Zip was found on PATH. Install Go (recommended, builds the native JavaFarmer single-exe launcher) or 7-Zip to pack $OutputExe."
        }
        Write-Host "==> Step 4-5/5: Go not found; packing single self-extracting .exe via 7-Zip SFX..." -ForegroundColor Yellow
        $SfxMod = Join-Path (Split-Path -Parent $SevenZip) "7z.sfx"
        $Archive = Join-Path $Work "payload.7z"
        & $SevenZip a -t7z -mx=5 $Archive (Join-Path $Stage "*") | Out-Null
        cmd /c copy /b "`"$SfxMod`"" + "`"$Archive`"" "`"$OutputExe`"" | Out-Null
    }

    $FileInfo = Get-Item $OutputExe
    $SizeMiB = [Math]::Round($FileInfo.Length / 1MB, 1)
    $OutSha = (Get-FileHash -Path $OutputExe -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ""
    Write-Host "==> Single Offline .exe Built Successfully!" -ForegroundColor Green
    Write-Host "    Output : $OutputExe" -ForegroundColor Green
    Write-Host "    Size   : $SizeMiB MiB" -ForegroundColor Green
    Write-Host "    SHA256 : $OutSha" -ForegroundColor Green
    Write-Host "    Contains: Game + BepInEx + JavaFarmer Mod + VS Code (14 extensions) + RStudio + R + tidyverse + Beekeeper Studio (x64)." -ForegroundColor Green
} finally {
    Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue
}
