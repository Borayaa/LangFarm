<#
.SYNOPSIS
    Installs portable real Visual Studio Code (+ ALL 14 official language extensions),
    portable RStudio Desktop, portable R + tidyverse (plus DBI, RSQLite, jsonlite, languageserver),
    and portable Beekeeper Studio (Windows x64) into JavaFarmer's studios/ folder so everything works
    100% offline inside The Farmer Was Replaced (and packs into ONE single .exe).
    Emits structured @@PROGRESS|<percent>|<message> lines for live progress bars.
#>
param(
    [string]$TargetDir = "",
    [switch]$ForcePortableRStudio,
    [switch]$FromSource,
    [switch]$SkipExtensions,
    [switch]$SkipTidyverse
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$StudiosRoot = if ([string]::IsNullOrWhiteSpace($TargetDir)) { Join-Path $ScriptDir "studios" } else { $TargetDir }
$VsCodeDir = Join-Path $StudiosRoot "vscode"
$VsCodeData = Join-Path $StudiosRoot "vscode-data"
$VsCodeExt = Join-Path $StudiosRoot "vscode-extensions"
$PythonDir = Join-Path $StudiosRoot "python"
$UvDir = Join-Path $StudiosRoot "uv"
$RStudioDir = Join-Path $StudiosRoot "rstudio"
$RStudioData = Join-Path $StudiosRoot "rstudio-data"
$RDir = Join-Path $StudiosRoot "r"
$RLibDir = Join-Path $StudiosRoot "r-library"
$BeekeeperDir = Join-Path $StudiosRoot "beekeeper"
$BeekeeperData = Join-Path $StudiosRoot "beekeeper-data"

function Emit-Progress {
    param([int]$Percent, [string]$Message)
    $p = [Math]::Max(0, [Math]::Min(100, $Percent))
    Write-Output "@@PROGRESS|$p|$Message"
}

New-Item -ItemType Directory -Force -Path $StudiosRoot, $VsCodeDir, $VsCodeData, $VsCodeExt, $PythonDir, $UvDir, $RStudioDir, $RStudioData, $RDir, $RLibDir, $BeekeeperDir, $BeekeeperData | Out-Null

$VsCodeExtensions = @(
    "ms-python.python",
    "ms-python.vscode-pylance",
    "vscjava.vscode-java-pack",
    "redhat.java",
    "REditorSupport.r",
    "REditorSupport.r-syntax",
    "alexcvzz.vscode-sqlite",
    "mtxr.sqltools",
    "mtxr.sqltools-driver-sqlite",
    "ms-vscode.cpptools",
    "ms-dotnettools.csharp",
    "rust-lang.rust-analyzer",
    "ziglang.vscode-zig",
    "dbaeumer.vscode-eslint"
)

$RPackages = @(
    "tidyverse",
    "DBI",
    "RSQLite",
    "jsonlite",
    "languageserver"
)

Emit-Progress 2 "Preparing portable studios workspace..."

if ($FromSource) {
    $VendorDir = Join-Path $ScriptDir "vendor"
    New-Item -ItemType Directory -Force -Path $VendorDir | Out-Null
    if (-not (Test-Path (Join-Path $VendorDir "vscode"))) { git clone --depth 1 https://github.com/microsoft/vscode.git (Join-Path $VendorDir "vscode") }
    if (-not (Test-Path (Join-Path $VendorDir "rstudio"))) { git clone --depth 1 https://github.com/rstudio/rstudio.git (Join-Path $VendorDir "rstudio") }
    if (-not (Test-Path (Join-Path $VendorDir "beekeeper-studio"))) { git clone --depth 1 https://github.com/beekeeper-studio/beekeeper-studio.git (Join-Path $VendorDir "beekeeper-studio") }
}

# 1. Portable Visual Studio Code (official Windows x64 zip)
$CodeExe = Join-Path $VsCodeDir "Code.exe"
$CodeCli = Join-Path $VsCodeDir "bin\code.cmd"
if (-not (Test-Path $CodeExe)) {
    Emit-Progress 5 "[1/5] Downloading portable Visual Studio Code (win32-x64)..."
    $zip = Join-Path $env:TEMP "javafarmer-vscode.zip"
    Invoke-WebRequest -Uri "https://code.visualstudio.com/sha/download?build=stable&os=win32-x64-archive" -OutFile $zip
    Emit-Progress 14 "[1/5] Extracting portable Visual Studio Code..."
    Expand-Archive -Path $zip -DestinationPath $VsCodeDir -Force
    Remove-Item -Force $zip -ErrorAction SilentlyContinue
} else {
    Emit-Progress 16 "[1/5] Portable Visual Studio Code already installed."
}

# 2. Install ALL 14 official VS Code language extensions
if (-not $SkipExtensions -and (Test-Path $CodeCli)) {
    $extCount = $VsCodeExtensions.Count
    for ($i = 0; $i -lt $extCount; $i++) {
        $ext = $VsCodeExtensions[$i]
        $pct = 18 + [int](($i / [double]$extCount) * 26)
        Emit-Progress $pct "[2/5] Installing VS Code extension ($($i + 1)/$extCount): $ext"
        & $CodeCli --user-data-dir "$VsCodeData" --extensions-dir "$VsCodeExt" --install-extension $ext --force | Out-Null
    }
}

function Test-PeX64 {
    param([string]$Path)
    if (-not (Test-Path $Path)) { return $false }
    try {
        $bytes = [System.IO.File]::ReadAllBytes($Path)
        if ($bytes.Length -lt 64 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return $false }
        $peOff = [BitConverter]::ToInt32($bytes, 0x3C)
        if ($peOff -lt 0 -or ($peOff + 6) -gt $bytes.Length) { return $false }
        if ($bytes[$peOff] -ne 0x50 -or $bytes[$peOff + 1] -ne 0x45 -or $bytes[$peOff + 2] -ne 0 -or $bytes[$peOff + 3] -ne 0) { return $false }
        $machine = [BitConverter]::ToUInt16($bytes, $peOff + 4)
        return ($machine -eq 0x8664)
    } catch {
        return $false
    }
}

function Unpack-BeekeeperPortable {
    param([string]$ExePath, [string]$OutDir)
    $sevenZ = (Get-Command 7z.exe -ErrorAction SilentlyContinue)?.Source
    if (-not $sevenZ) {
        $sevenZ = @("C:\Program Files\7-Zip\7z.exe", "C:\Program Files (x86)\7-Zip\7z.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $sevenZ) { return $false }
    $stage = Join-Path $OutDir ".tmp-bk-unpack"
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    try {
        & $sevenZ x -y "-o$stage" "$ExePath" | Out-Null
        $app7z = Join-Path $stage '$PLUGINSDIR\app-64.7z'
        if (-not (Test-Path $app7z)) { return $false }
        $appDir = Join-Path $stage "app"
        New-Item -ItemType Directory -Force -Path $appDir | Out-Null
        & $sevenZ x -y "-o$appDir" "$app7z" | Out-Null
        $unpackedExe = Join-Path $appDir "Beekeeper Studio.exe"
        if (-not (Test-PeX64 -Path $unpackedExe)) { return $false }
        Remove-Item -Force $ExePath -ErrorAction SilentlyContinue
        Get-ChildItem -Path $appDir | Move-Item -Destination $OutDir -Force
        return $true
    } catch {
        return $false
    } finally {
        Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
    }
}

# 3. Portable Beekeeper Studio (Windows x64 — explicitly excluding arm64/ia32 builds!)
$BkTarget = Join-Path $BeekeeperDir "Beekeeper Studio.exe"
$BkUnpacked = (Test-PeX64 -Path $BkTarget) -and (Test-Path (Join-Path $BeekeeperDir "resources\app.asar"))
if (-not $BkUnpacked) {
    Get-ChildItem -Path $BeekeeperDir -Filter "*.exe" -ErrorAction SilentlyContinue | ForEach-Object {
        if (-not (Test-PeX64 -Path $_.FullName)) {
            Remove-Item -Force $_.FullName -ErrorAction SilentlyContinue
        }
    }
    $ExistingBk = Get-ChildItem -Path $BeekeeperDir -Filter "*.exe" -ErrorAction SilentlyContinue | Where-Object { Test-PeX64 -Path $_.FullName } | Select-Object -First 1
    if (-not $ExistingBk) {
        Emit-Progress 46 "[3/5] Downloading portable Beekeeper Studio (Windows x64)..."
        $headers = @{ "User-Agent" = "JavaFarmer-Studio-Setup" }
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/beekeeper-studio/beekeeper-studio/releases/latest" -Headers $headers
        $x64Assets = $rel.assets | Where-Object { $_.name -match "\.exe$" -and $_.name -notmatch "(?i)arm64|aarch64|ia32|x86|32bit" }
        $asset = $x64Assets | Where-Object { $_.name -match "(?i)portable" } | Select-Object -First 1
        if (-not $asset) {
            $asset = $x64Assets | Select-Object -First 1
        }
        if (-not $asset) {
            throw "Could not locate portable Windows x64 .exe asset in latest Beekeeper Studio release."
        }
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $BkTarget
        if (-not (Test-PeX64 -Path $BkTarget)) {
            Remove-Item -Force $BkTarget -ErrorAction SilentlyContinue
            throw "Downloaded Beekeeper Studio asset ($($asset.name)) is not a Windows x64 PE executable."
        }
        Unpack-BeekeeperPortable -ExePath $BkTarget -OutDir $BeekeeperDir | Out-Null
        Emit-Progress 56 "[3/5] Portable Beekeeper Studio (x64) ready."
    } else {
        Unpack-BeekeeperPortable -ExePath $ExistingBk.FullName -OutDir $BeekeeperDir | Out-Null
        Emit-Progress 56 "[3/5] Portable Beekeeper Studio (x64) already installed."
    }
} else {
    Emit-Progress 56 "[3/6] Unpacked Beekeeper Studio (x64) already installed."
}

# 3b. Portable uv (Windows x64) + Portable Python (Windows x64 python-build-standalone)
$UvExe = Join-Path $UvDir "uv.exe"
if (-not (Test-PeX64 -Path $UvExe)) {
    if (Test-Path $UvExe) { Remove-Item -Force $UvExe -ErrorAction SilentlyContinue }
    Emit-Progress 57 "[3b/6] Downloading portable uv (Windows x64)..."
    $headers = @{ "User-Agent" = "JavaFarmer-Studio-Setup" }
    $uvRel = Invoke-RestMethod -Uri "https://api.github.com/repos/astral-sh/uv/releases/latest" -Headers $headers
    $uvAsset = $uvRel.assets | Where-Object { $_.name -match "(?i)x86_64.*windows.*\.zip$" -and $_.name -notmatch "sha256" } | Select-Object -First 1
    if (-not $uvAsset) { throw "Could not locate Windows x64 uv .zip in latest astral-sh/uv release." }
    $uvZip = Join-Path $env:TEMP "javafarmer-uv.zip"
    Invoke-WebRequest -Uri $uvAsset.browser_download_url -OutFile $uvZip
    Expand-Archive -Path $uvZip -DestinationPath $UvDir -Force
    Remove-Item -Force $uvZip -ErrorAction SilentlyContinue
    if (-not (Test-Path $UvExe)) {
        $nestedUv = Get-ChildItem -Path $UvDir -Directory | Select-Object -First 1
        if ($nestedUv -and (Test-Path (Join-Path $nestedUv.FullName "uv.exe"))) {
            Get-ChildItem -Path $nestedUv.FullName | Move-Item -Destination $UvDir -Force
            Remove-Item -Recurse -Force $nestedUv.FullName -ErrorAction SilentlyContinue
        }
    }
    if (-not (Test-PeX64 -Path $UvExe)) { throw "Extracted uv.exe is not a valid Windows x64 executable." }
}

$PythonExe = Join-Path $PythonDir "python.exe"
if (-not (Test-PeX64 -Path $PythonExe)) {
    if (Test-Path $PythonExe) { Remove-Item -Force $PythonExe -ErrorAction SilentlyContinue }
    Emit-Progress 58 "[3b/6] Downloading portable Python (Windows x64)..."
    $headers = @{ "User-Agent" = "JavaFarmer-Studio-Setup" }
    $pyRel = Invoke-RestMethod -Uri "https://api.github.com/repos/astral-sh/python-build-standalone/releases/latest" -Headers $headers
    $pyCandidates = $pyRel.assets | Where-Object {
        $_.name -match "(?i)x86_64-pc-windows-msvc.*install_only.*\.tar\.gz$" -and
        $_.name -notmatch "(?i)debug|freethreaded|noopt"
    }
    $pyAsset = $pyCandidates | Where-Object { $_.name -match "cpython-3\.12\." -and $_.name -match "install_only_stripped" } | Select-Object -First 1
    if (-not $pyAsset) { $pyAsset = $pyCandidates | Where-Object { $_.name -match "cpython-3\.12\." } | Select-Object -First 1 }
    if (-not $pyAsset) { $pyAsset = $pyCandidates | Select-Object -First 1 }
    if (-not $pyAsset) { throw "Could not locate Windows x64 install_only Python archive in latest python-build-standalone release." }
    $pyTar = Join-Path $env:TEMP "javafarmer-python.tar.gz"
    Invoke-WebRequest -Uri $pyAsset.browser_download_url -OutFile $pyTar
    & tar.exe -xzf $pyTar --strip-components=1 -C $PythonDir
    Remove-Item -Force $pyTar -ErrorAction SilentlyContinue
    if (-not (Test-PeX64 -Path $PythonExe)) { throw "Extracted python.exe is not a valid Windows x64 executable." }
}

# 4. Portable R for Windows + tidyverse/DBI/RSQLite/jsonlite
function Find-Rscript {
    param([string]$Root)
    foreach ($c in @((Join-Path $Root "bin\x64\Rscript.exe"), (Join-Path $Root "bin\Rscript.exe"))) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

$PortableRscript = Find-Rscript -Root $RDir
if (-not $PortableRscript) {
    $SystemRDir = $null
    if (Test-Path "C:\Program Files\R") {
        $latestSysR = Get-ChildItem -Path "C:\Program Files\R" -Directory | Sort-Object Name -Descending | Select-Object -First 1
        if ($latestSysR -and (Find-Rscript -Root $latestSysR.FullName)) {
            $SystemRDir = $latestSysR.FullName
        }
    }

    if ($SystemRDir -and -not $ForcePortableRStudio) {
        Emit-Progress 60 "[4/5] Copying R runtime into portable studios/r/..."
        Copy-Item -Path (Join-Path $SystemRDir "*") -Destination $RDir -Recurse -Force
        $PortableRscript = Find-Rscript -Root $RDir
    } else {
        Emit-Progress 58 "[4/5] Downloading portable R for Windows from CRAN..."
        $cranBase = "https://cran.r-project.org/bin/windows/base/"
        $cranHtml = Invoke-WebRequest -Uri $cranBase -UseBasicParsing
        $rm = [regex]::Match($cranHtml.Content, 'R-[0-9]+\.[0-9]+\.[0-9]+-win\.exe')
        if (-not $rm.Success) {
            throw "Could not resolve CRAN R Windows installer URL."
        }
        $rInstaller = Join-Path $env:TEMP $rm.Value
        Invoke-WebRequest -Uri ($cranBase + $rm.Value) -OutFile $rInstaller
        Emit-Progress 66 "[4/5] Unpacking portable R into studios/r/..."
        $proc = Start-Process -FilePath $rInstaller -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/NOICONS", "/DIR=`"$RDir`"", "/TASKS=`"`"" -Wait -PassThru
        Remove-Item -Force $rInstaller -ErrorAction SilentlyContinue
        $PortableRscript = Find-Rscript -Root $RDir
        if (-not $PortableRscript) {
            throw "Portable R unpack finished (exit $($proc.ExitCode)) but Rscript.exe was not found in $RDir."
        }
    }
}

if (-not $SkipTidyverse) {
    $RscriptToUse = $PortableRscript
    if (-not $RscriptToUse) {
        $cmd = Get-Command Rscript.exe -ErrorAction SilentlyContinue
        if ($cmd) { $RscriptToUse = $cmd.Source }
    }
    if ($RscriptToUse) {
        Emit-Progress 72 "[4/5] Installing tidyverse, DBI, RSQLite & jsonlite into studios/r-library/..."
        $rLibForward = $RLibDir.Replace('\', '/')
        $pkgList = ($RPackages | ForEach-Object { "'$_'" }) -join ', '
        $rExpr = "dir.create('$rLibForward', recursive=TRUE, showWarnings=FALSE); .libPaths(c('$rLibForward', .libPaths())); pkgs <- c($pkgList); need <- pkgs[!pkgs %in% rownames(installed.packages(lib.loc='$rLibForward'))]; if (length(need) > 0) install.packages(need, lib='$rLibForward', repos='https://cloud.r-project.org', type='binary', dependencies=TRUE); cat('tidyverse ok\n')"
        & $RscriptToUse --vanilla -e $rExpr | Out-Null
    }
}

# 5. Portable RStudio Desktop (official Posit Windows zip)
$RStudioExe = Join-Path $RStudioDir "rstudio.exe"
if (-not (Test-Path $RStudioExe) -and -not (Test-Path (Join-Path $RStudioDir "bin\rstudio.exe"))) {
    Emit-Progress 82 "[5/5] Downloading portable RStudio Desktop (Windows zip)..."
    $dlPage = Invoke-WebRequest -Uri "https://posit.co/download/rstudio-desktop/" -UseBasicParsing
    $m = [regex]::Match($dlPage.Content, 'https://download1\.rstudio\.org/electron/windows/RStudio-[0-9\.\-]+\.zip')
    if (-not $m.Success) {
        throw "Could not resolve Posit RStudio portable zip URL."
    }
    $rzip = Join-Path $env:TEMP "javafarmer-rstudio.zip"
    Invoke-WebRequest -Uri $m.Value -OutFile $rzip
    Emit-Progress 92 "[5/5] Extracting portable RStudio Desktop..."
    Expand-Archive -Path $rzip -DestinationPath $RStudioDir -Force
    Remove-Item -Force $rzip -ErrorAction SilentlyContinue
    $nested = Get-ChildItem -Path $RStudioDir -Directory | Select-Object -First 1
    if ($nested -and ((Test-Path (Join-Path $nested.FullName "rstudio.exe")) -or (Test-Path (Join-Path $nested.FullName "bin\rstudio.exe")))) {
        Get-ChildItem -Path $nested.FullName | Move-Item -Destination $RStudioDir -Force
        Remove-Item -Recurse -Force $nested.FullName -ErrorAction SilentlyContinue
    }
}

Emit-Progress 100 "All portable studios ready (VS Code + 14 ext, Python + uv, RStudio + R + tidyverse, Beekeeper Studio x64)!"
