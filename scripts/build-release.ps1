<#
.SYNOPSIS
    Builds WinHotKey release artifacts:
    1) Portable folder & ZIP (with portable.flag)
    2) Per-user Windows Installer Setup.exe via Inno Setup 6 (without portable.flag, F-15)
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [switch]$SkipTests,
    [switch]$SkipPortable,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$CsprojPath = Join-Path $RepoRoot "src\WinHotKey\WinHotKey.csproj"
$SlnPath = Join-Path $RepoRoot "WinHotKey.sln"
$IssPath = Join-Path $RepoRoot "installer\WinHotKey.iss"
$DistRoot = Join-Path $RepoRoot "dist"

# Auto-read <Version> from WinHotKey.csproj when not explicitly provided
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csprojXml = Get-Content -Path $CsprojPath -Raw -Encoding UTF8
    $Version = ($csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not determine <Version> from $CsprojPath"
    }
}

Write-Host "=== WinHotKey v$Version Release Build ===" -ForegroundColor Cyan

# Ensure dotnet is resolvable (handle newly installed SDK in current session)
$dotnetExe = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1)
if (-not $dotnetExe -and (Test-Path "C:\Program Files\dotnet\dotnet.exe")) {
    $dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
}
if (-not $dotnetExe) {
    throw "dotnet CLI not found. Install .NET 10 SDK first."
}

if (-not $SkipTests) {
    Write-Host "`n[1/4] Running unit tests..." -ForegroundColor Yellow
    & $dotnetExe test $SlnPath -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed (exit $LASTEXITCODE)." }
}

# Stage publish and archive/installer outputs in %TEMP% first to avoid cloud sync (Google Drive/OneDrive) file locks
$StageRoot = Join-Path $env:TEMP ("WinHotKey-ReleaseStage-$Version-" + [Guid]::NewGuid().ToString("N"))
$StageDir = Join-Path $StageRoot "publish"
$StageOutDir = Join-Path $StageRoot "out"
New-Item -ItemType Directory -Path $StageDir, $StageOutDir -Force | Out-Null

try {
    Write-Host "`n[2/4] Publishing self-contained win-x64 (TRD §9.2 profile)..." -ForegroundColor Yellow
    & $dotnetExe publish $CsprojPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=false `
        -p:EnableCompressionInSingleFile=false `
        -p:PublishReadyToRun=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $StageDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }

    Copy-Item (Join-Path $RepoRoot "README.txt") $StageDir -Force
    Copy-Item (Join-Path $RepoRoot "LICENSE.txt") $StageDir -Force
    Copy-Item (Join-Path $RepoRoot "THIRD-PARTY-NOTICES.txt") $StageDir -Force

    New-Item -ItemType Directory -Path $DistRoot -Force | Out-Null

    if (-not $SkipPortable) {
        Write-Host "`n[3/4] Creating portable ZIP..." -ForegroundColor Yellow
        $PortableInner = Join-Path $StageRoot "WinHotKey"
        New-Item -ItemType Directory -Path $PortableInner -Force | Out-Null
        Copy-Item (Join-Path $StageDir "*") $PortableInner -Recurse -Force
        New-Item -ItemType File -Path (Join-Path $PortableInner "portable.flag") -Force | Out-Null

        $StagedZip = Join-Path $StageOutDir "WinHotKey-$Version-win-x64.zip"
        Compress-Archive -Path $PortableInner -DestinationPath $StagedZip -CompressionLevel Optimal

        $ZipPath = Join-Path $DistRoot "WinHotKey-$Version-win-x64.zip"
        Copy-Item $StagedZip $ZipPath -Force

        $zipMb = [math]::Round((Get-Item $ZipPath).Length / 1MB, 2)
        Write-Host "  Created: $ZipPath ($zipMb MB)" -ForegroundColor Green
    }

    if (-not $SkipInstaller) {
        Write-Host "`n[4/4] Building per-user Windows Installer (Inno Setup 6)..." -ForegroundColor Yellow
        $isccCandidates = @(
            (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1),
            (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
            "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
            "C:\Program Files\Inno Setup 6\ISCC.exe"
        ) | Where-Object { $_ -and (Test-Path $_) }

        $iscc = $isccCandidates | Select-Object -First 1
        if (-not $iscc) {
            throw "Inno Setup Compiler (ISCC.exe) not found. Install JRSoftware.InnoSetup."
        }

        & $iscc "/DAppVersion=$Version" "/DSourceDir=$StageDir" "/DOutputDir=$StageOutDir" $IssPath
        if ($LASTEXITCODE -ne 0) { throw "ISCC failed (exit $LASTEXITCODE)." }

        $StagedSetup = Join-Path $StageOutDir "WinHotKey-$Version-Setup.exe"
        $SetupPath = Join-Path $DistRoot "WinHotKey-$Version-Setup.exe"
        Copy-Item $StagedSetup $SetupPath -Force

        $setupMb = [math]::Round((Get-Item $SetupPath).Length / 1MB, 2)
        Write-Host "  Created: $SetupPath ($setupMb MB)" -ForegroundColor Green
    }
}
finally {
    if (Test-Path $StageRoot) {
        Remove-Item -Path $StageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "`nDone!" -ForegroundColor Cyan
