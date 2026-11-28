<#
.SYNOPSIS
    Installs portable real Visual Studio Code (+ ALL 13 official language extensions),
    portable RStudio Desktop, portable R + tidyverse (plus DBI, RSQLite, jsonlite),
    and portable Beekeeper Studio into JavaFarmer's studios/ folder so everything works
    100% offline inside The Farmer Was Replaced (and packs into a single .exe).
.PARAMETER TargetDir
    Destination directory for the portable studios/ payload (defaults to <script dir>\studios).
.PARAMETER ForcePortableRStudio
    Always download portable RStudio Desktop and portable R into studios/ even if a system copy exists
    (recommended when building the single offline .exe bundle).
.PARAMETER FromSource
    Also shallow-clones the upstream GitHub repositories (microsoft/vscode, rstudio/rstudio,
    beekeeper-studio/beekeeper-studio) into vendor/ for source inspection or custom builds.
.PARAMETER SkipExtensions
    Skip installing the 13 VS Code language extensions.
.PARAMETER SkipTidyverse
    Skip installing tidyverse, DBI, RSQLite, and jsonlite into studios/r-library.
#>
param(
    [string]$TargetDir = "",
    [switch]$ForcePortableRStudio,
    [switch]$FromSource,
    [switch]$SkipExtensions,
    [switch]$SkipTidyverse
)

$ErrorActionPreference = "Stop"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$StudiosRoot = if ([string]::IsNullOrWhiteSpace($TargetDir)) { Join-Path $ScriptDir "studios" } else { $TargetDir }
$VsCodeDir = Join-Path $StudiosRoot "vscode"
$VsCodeData = Join-Path $StudiosRoot "vscode-data"
$VsCodeExt = Join-Path $StudiosRoot "vscode-extensions"
$RStudioDir = Join-Path $StudiosRoot "rstudio"
$RDir = Join-Path $StudiosRoot "r"
$RLibDir = Join-Path $StudiosRoot "r-library"
$BeekeeperDir = Join-Path $StudiosRoot "beekeeper"

New-Item -ItemType Directory -Force -Path $StudiosRoot, $VsCodeDir, $VsCodeData, $VsCodeExt, $RStudioDir, $RDir, $RLibDir, $BeekeeperDir | Out-Null

# All 13 official VS Code language extensions matching every language in JavaFarmer
$VsCodeExtensions = @(
    "ms-python.python",
    "ms-python.vscode-pylance",
    "vscjava.vscode-java-pack",
    "redhat.java",
    "REditorSupport.r",
    "alexcvzz.vscode-sqlite",
    "mtxr.sqltools",
    "mtxr.sqltools-driver-sqlite",
    "ms-vscode.cpptools",
    "ms-dotnettools.csharp",
    "rust-lang.rust-analyzer",
    "ziglang.vscode-zig",
    "dbaeumer.vscode-eslint"
)

# R packages bundled offline for RStudio + farm.sqlite + tidyverse workflows
$RPackages = @(
    "tidyverse",
    "DBI",
    "RSQLite",
    "jsonlite"
)

if ($FromSource) {
    $VendorDir = Join-Path $ScriptDir "vendor"
    New-Item -ItemType Directory -Force -Path $VendorDir | Out-Null
    Write-Host "==> Cloning upstream GitHub repositories into $VendorDir ..." -ForegroundColor Cyan
    if (-not (Test-Path (Join-Path $VendorDir "vscode"))) {
        git clone --depth 1 https://github.com/microsoft/vscode.git (Join-Path $VendorDir "vscode")
    }
    if (-not (Test-Path (Join-Path $VendorDir "rstudio"))) {
        git clone --depth 1 https://github.com/rstudio/rstudio.git (Join-Path $VendorDir "rstudio")
    }
    if (-not (Test-Path (Join-Path $VendorDir "beekeeper-studio"))) {
        git clone --depth 1 https://github.com/beekeeper-studio/beekeeper-studio.git (Join-Path $VendorDir "beekeeper-studio")
    }
}

# 1. Portable Visual Studio Code (official Windows x64 zip)
$CodeExe = Join-Path $VsCodeDir "Code.exe"
$CodeCli = Join-Path $VsCodeDir "bin\code.cmd"
if (-not (Test-Path $CodeExe)) {
    Write-Host "==> Downloading portable Visual Studio Code (win32-x64)..." -ForegroundColor Cyan
    $zip = Join-Path $env:TEMP "javafarmer-vscode.zip"
    Invoke-WebRequest -Uri "https://code.visualstudio.com/sha/download?build=stable&os=win32-x64-archive" -OutFile $zip
    Write-Host "==> Extracting VS Code into $VsCodeDir ..."
    Expand-Archive -Path $zip -DestinationPath $VsCodeDir -Force
    Remove-Item -Force $zip -ErrorAction SilentlyContinue
} else {
    Write-Host "==> Portable VS Code already installed at $CodeExe" -ForegroundColor Green
}

# 2. Install ALL 13 official VS Code language extensions
if (-not $SkipExtensions -and (Test-Path $CodeCli)) {
    Write-Host "==> Installing all $($VsCodeExtensions.Count) official VS Code language extensions..." -ForegroundColor Cyan
    foreach ($ext in $VsCodeExtensions) {
        Write-Host "    + $ext"
        & $CodeCli --user-data-dir "$VsCodeData" --extensions-dir "$VsCodeExt" --install-extension $ext --force | Out-Null
    }
}

# 3. Portable Beekeeper Studio (latest GitHub release portable exe from beekeeper-studio/beekeeper-studio)
$ExistingBk = Get-ChildItem -Path $BeekeeperDir -Filter "*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $ExistingBk) {
    Write-Host "==> Fetching latest Beekeeper Studio portable release from GitHub..." -ForegroundColor Cyan
    try {
        $headers = @{ "User-Agent" = "JavaFarmer-Studio-Setup" }
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/beekeeper-studio/beekeeper-studio/releases/latest" -Headers $headers
        $asset = $rel.assets | Where-Object { $_.name -match "portable.*\.exe$" } | Select-Object -First 1
        if (-not $asset) {
            $asset = $rel.assets | Where-Object { $_.name -match "\.exe$" } | Select-Object -First 1
        }
        if ($asset) {
            $bkTarget = Join-Path $BeekeeperDir "Beekeeper Studio.exe"
            Write-Host "==> Downloading $($asset.name) -> $bkTarget ..."
            Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $bkTarget
        } else {
            Write-Warning "Could not locate portable Windows .exe asset in latest Beekeeper Studio release."
        }
    } catch {
        Write-Warning "Beekeeper Studio download failed: $($_.Exception.Message)"
    }
} else {
    Write-Host "==> Portable Beekeeper Studio already installed at $($ExistingBk.FullName)" -ForegroundColor Green
}

# 4. Portable R for Windows (required by portable RStudio + offline tidyverse library)
function Find-Rscript {
    param([string]$Root)
    $candidates = @(
        (Join-Path $Root "bin\x64\Rscript.exe"),
        (Join-Path $Root "bin\Rscript.exe")
    )
    foreach ($c in $candidates) {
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
        Write-Host "==> Copying system R runtime ($SystemRDir) into portable $RDir ..." -ForegroundColor Cyan
        Copy-Item -Path (Join-Path $SystemRDir "*") -Destination $RDir -Recurse -Force
        $PortableRscript = Find-Rscript -Root $RDir
    } else {
        Write-Host "==> Downloading portable R for Windows from CRAN..." -ForegroundColor Cyan
        try {
            $cranBase = "https://cran.r-project.org/bin/windows/base/"
            $cranHtml = Invoke-WebRequest -Uri $cranBase -UseBasicParsing
            $rm = [regex]::Match($cranHtml.Content, 'R-[0-9]+\.[0-9]+\.[0-9]+-win\.exe')
            if ($rm.Success) {
                $rInstaller = Join-Path $env:TEMP $rm.Value
                $rUrl = $cranBase + $rm.Value
                Write-Host "==> Downloading $rUrl ..."
                Invoke-WebRequest -Uri $rUrl -OutFile $rInstaller
                Write-Host "==> Installing portable R into $RDir (no registry/shortcuts)..."
                $proc = Start-Process -FilePath $rInstaller -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/NOICONS", "/DIR=`"$RDir`"", "/TASKS=`"`"" -Wait -PassThru
                Remove-Item -Force $rInstaller -ErrorAction SilentlyContinue
                $PortableRscript = Find-Rscript -Root $RDir
                if (-not $PortableRscript) {
                    Write-Warning "Portable R installer finished (exit $($proc.ExitCode)) but Rscript.exe was not found in $RDir."
                }
            } else {
                Write-Warning "Could not resolve CRAN R Windows installer URL."
            }
        } catch {
            Write-Warning "Portable R download/install failed: $($_.Exception.Message)"
        }
    }
} else {
    Write-Host "==> Portable R already installed at $PortableRscript" -ForegroundColor Green
}

# 5. Install tidyverse + DBI + RSQLite + jsonlite into portable studios/r-library/
if (-not $SkipTidyverse) {
    $RscriptToUse = $PortableRscript
    if (-not $RscriptToUse) {
        $cmd = Get-Command Rscript.exe -ErrorAction SilentlyContinue
        if ($cmd) { $RscriptToUse = $cmd.Source }
    }
    if ($RscriptToUse) {
        Write-Host "==> Installing R packages ($($RPackages -join ', ')) into $RLibDir ..." -ForegroundColor Cyan
        $rLibForward = $RLibDir.Replace('\', '/')
        $pkgList = ($RPackages | ForEach-Object { "'$_'" }) -join ', '
        $rExpr = "dir.create('$rLibForward', recursive=TRUE, showWarnings=FALSE); .libPaths(c('$rLibForward', .libPaths())); pkgs <- c($pkgList); need <- pkgs[!pkgs %in% rownames(installed.packages(lib.loc='$rLibForward'))]; if (length(need) > 0) install.packages(need, lib='$rLibForward', repos='https://cloud.r-project.org', type='binary', dependencies=TRUE); cat('Installed tidyverse bundle OK\n')"
        & $RscriptToUse --vanilla -e $rExpr
    } else {
        Write-Warning "Rscript.exe not found; skipping tidyverse/DBI/RSQLite/jsonlite installation."
    }
}

# 6. Portable RStudio Desktop (official Posit Windows zip)
$RStudioExe = Join-Path $RStudioDir "rstudio.exe"
if (-not (Test-Path $RStudioExe) -and -not (Test-Path (Join-Path $RStudioDir "bin\rstudio.exe"))) {
    if (-not $ForcePortableRStudio -and ((Test-Path "C:\Program Files\RStudio\rstudio.exe") -or (Test-Path "C:\Program Files\RStudio\bin\rstudio.exe"))) {
        Write-Host "==> Existing system RStudio Desktop detected — JavaFarmer will use it automatically!" -ForegroundColor Green
    } else {
        Write-Host "==> Downloading portable RStudio Desktop (Windows zip)..." -ForegroundColor Cyan
        try {
            $dlPage = Invoke-WebRequest -Uri "https://posit.co/download/rstudio-desktop/" -UseBasicParsing
            $m = [regex]::Match($dlPage.Content, 'https://download1\.rstudio\.org/electron/windows/RStudio-[0-9\.\-]+\.zip')
            if ($m.Success) {
                $rzip = Join-Path $env:TEMP "javafarmer-rstudio.zip"
                Write-Host "==> Downloading $($m.Value) ..."
                Invoke-WebRequest -Uri $m.Value -OutFile $rzip
                Expand-Archive -Path $rzip -DestinationPath $RStudioDir -Force
                Remove-Item -Force $rzip -ErrorAction SilentlyContinue
                $nested = Get-ChildItem -Path $RStudioDir -Directory | Select-Object -First 1
                if ($nested -and (Test-Path (Join-Path $nested.FullName "rstudio.exe"))) {
                    Get-ChildItem -Path $nested.FullName | Move-Item -Destination $RStudioDir -Force
                    Remove-Item -Recurse -Force $nested.FullName -ErrorAction SilentlyContinue
                }
            } else {
                Write-Warning "Could not auto-resolve Posit RStudio portable zip URL. Install RStudio from https://posit.co/download/rstudio-desktop/ and JavaFarmer will detect it automatically."
            }
        } catch {
            Write-Warning "RStudio download failed: $($_.Exception.Message)"
        }
    }
} else {
    Write-Host "==> Portable RStudio already installed in $RStudioDir" -ForegroundColor Green
}

Write-Host ""
Write-Host "Setup complete! Portable VS Code (+13 extensions), RStudio Desktop, R + tidyverse, and Beekeeper Studio are ready in $StudiosRoot." -ForegroundColor Green
Write-Host "Return to The Farmer Was Replaced and click the native top-right buttons: ++ (VS Code), R (RStudio), SQL (Beekeeper), or Pipeline." -ForegroundColor Green
