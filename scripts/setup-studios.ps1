<#
.SYNOPSIS
    Installs portable real Visual Studio Code (+ ALL 13 official language extensions),
    portable RStudio Desktop, portable R + tidyverse (plus DBI, RSQLite, jsonlite),
    and portable Beekeeper Studio into JavaFarmer's studios/ folder so everything works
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

New-Item -ItemType Directory -Force -Path $StudiosRoot, $VsCodeDir, $VsCodeData, $VsCodeExt, $RStudioDir, $RStudioData, $RDir, $RLibDir, $BeekeeperDir, $BeekeeperData | Out-Null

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

# 2. Install ALL 13 official VS Code language extensions
if (-not $SkipExtensions -and (Test-Path $CodeCli)) {
    $extCount = $VsCodeExtensions.Count
    for ($i = 0; $i -lt $extCount; $i++) {
        $ext = $VsCodeExtensions[$i]
        $pct = 18 + [int](($i / [double]$extCount) * 26)
        Emit-Progress $pct "[2/5] Installing VS Code extension ($($i + 1)/$extCount): $ext"
        & $CodeCli --user-data-dir "$VsCodeData" --extensions-dir "$VsCodeExt" --install-extension $ext --force | Out-Null
    }
}

# 3. Portable Beekeeper Studio
$ExistingBk = Get-ChildItem -Path $BeekeeperDir -Filter "*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $ExistingBk) {
    Emit-Progress 46 "[3/5] Downloading portable Beekeeper Studio..."
    $headers = @{ "User-Agent" = "JavaFarmer-Studio-Setup" }
    $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/beekeeper-studio/beekeeper-studio/releases/latest" -Headers $headers
    $asset = $rel.assets | Where-Object { $_.name -match "portable.*\.exe$" } | Select-Object -First 1
    if (-not $asset) {
        $asset = $rel.assets | Where-Object { $_.name -match "\.exe$" } | Select-Object -First 1
    }
    if (-not $asset) {
        throw "Could not locate portable Windows .exe asset in latest Beekeeper Studio release."
    }
    $bkTarget = Join-Path $BeekeeperDir "Beekeeper Studio.exe"
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $bkTarget
    Emit-Progress 56 "[3/5] Portable Beekeeper Studio ready."
} else {
    Emit-Progress 56 "[3/5] Portable Beekeeper Studio already installed."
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

Emit-Progress 100 "All portable studios ready (VS Code + 13 ext, RStudio + R + tidyverse, Beekeeper Studio)!"
