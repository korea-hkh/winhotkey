<#
.SYNOPSIS
    Builds the Microsoft Store MSIX package for WinHotKey (TRD §9.4 / F-22).
    - Default: unsigned Store submission package (dist\WinHotKey-<version>-x64.msix)
    - -DevSign: self-signed local sideload/WACK package (dist\WinHotKey-<version>-x64-dev.msix)
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [string]$IdentityName = "WinHotKey.Dev",
    [string]$Publisher = "CN=WinHotKeyDev",
    [string]$DisplayName = "WinHotKey",
    [string]$PublisherDisplayName = "WinHotKey",
    [switch]$DevSign,
    [switch]$SkipTests,
    [switch]$SkipPackage
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$CsprojPath = Join-Path $RepoRoot "src\WinHotKey\WinHotKey.csproj"
$SlnPath = Join-Path $RepoRoot "WinHotKey.sln"
$ManifestTemplatePath = Join-Path $RepoRoot "packaging\msix\Package.appxmanifest.template"
$AssetsDir = Join-Path $RepoRoot "packaging\msix\Assets"
$DistRoot = Join-Path $RepoRoot "dist"

# Auto-read <Version> from WinHotKey.csproj when not explicitly provided
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csprojXml = Get-Content -Path $CsprojPath -Raw -Encoding UTF8
    $Version = ($csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not determine <Version> from $CsprojPath"
    }
}

$versionParts = $Version.Split('.')
if ($versionParts.Count -eq 3) {
    $Version4Part = "$Version.0"
}
elseif ($versionParts.Count -eq 4) {
    $Version4Part = $Version
}
else {
    throw "Invalid Version '$Version'. Expected X.Y.Z or X.Y.Z.W"
}

Write-Host "=== WinHotKey v$Version Microsoft Store MSIX Build ===" -ForegroundColor Cyan
Write-Host "  Identity : $IdentityName ($Version4Part)" -ForegroundColor DarkGray
Write-Host "  Publisher: $Publisher" -ForegroundColor DarkGray

# Locate dotnet CLI
$dotnetExe = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1)
if (-not $dotnetExe -and (Test-Path "C:\Program Files\dotnet\dotnet.exe")) {
    $dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
}
if (-not $dotnetExe) {
    throw "dotnet CLI not found. Install .NET 10 SDK first."
}

function Find-WindowsSdkBinX64 {
    $kitsBinRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (-not (Test-Path $kitsBinRoot)) { return $null }

    $candidates = Get-ChildItem -Path $kitsBinRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending

    foreach ($dir in $candidates) {
        $x64 = Join-Path $dir.FullName "x64"
        if ((Test-Path (Join-Path $x64 "makeappx.exe")) -and (Test-Path (Join-Path $x64 "makepri.exe"))) {
            return $x64
        }
    }
    return $null
}

$sdkBin = $null
if (-not $SkipPackage) {
    $sdkBin = Find-WindowsSdkBinX64
    if (-not $sdkBin) {
        Write-Host ""
        Write-Host "[오류] Windows 11 SDK(makeappx.exe / makepri.exe)가 설치되어 있지 않습니다." -ForegroundColor Red
        Write-Host "아래 무료 설치 명령으로 Windows 11 SDK를 설치한 뒤 다시 실행해 주세요:" -ForegroundColor Yellow
        Write-Host "  winget install Microsoft.WindowsSDK.10.0.26100" -ForegroundColor White
        Write-Host "또는 Microsoft 공식 페이지에서 'Windows 11 SDK'를 설치할 수 있습니다." -ForegroundColor Gray
        exit 2
    }
    Write-Host "  Windows SDK: $sdkBin" -ForegroundColor DarkGray
}

# Verify visual assets exist (auto-generate if folder is empty)
if (-not (Test-Path $AssetsDir) -or ((Get-ChildItem -Path $AssetsDir -Filter "*.png" -ErrorAction SilentlyContinue).Count -eq 0)) {
    Write-Host "`n[0/4] Generating MSIX visual assets..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "generate-msix-assets.ps1") -OutputDir $AssetsDir
    if ($LASTEXITCODE -ne 0) { throw "Asset generation failed." }
}

if (-not $SkipTests) {
    Write-Host "`n[1/4] Running unit tests (net10.0-windows)..." -ForegroundColor Yellow
    & $dotnetExe test $SlnPath -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed (exit $LASTEXITCODE)." }
}

$StageRoot = Join-Path $env:TEMP ("WinHotKey-MsixStage-$Version-" + [Guid]::NewGuid().ToString("N"))
$StageDir = Join-Path $StageRoot "package"
$StageAssetsDir = Join-Path $StageDir "Assets"
$StageOutDir = Join-Path $StageRoot "out"
New-Item -ItemType Directory -Path $StageDir, $StageAssetsDir, $StageOutDir -Force | Out-Null

try {
    Write-Host "`n[2/4] Publishing MSIX build (IsMsixBuild=true, PublishSingleFile=false)..." -ForegroundColor Yellow
    & $dotnetExe publish $CsprojPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:IsMsixBuild=true `
        -p:PublishSingleFile=false `
        -p:PublishReadyToRun=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $StageDir
    if ($LASTEXITCODE -ne 0) { throw "MSIX dotnet publish failed (exit $LASTEXITCODE)." }

    # Explicitly exclude README.txt (contains GitHub/Ko-fi info) and portable.flag
    Remove-Item (Join-Path $StageDir "portable.flag") -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $StageDir "README.txt") -Force -ErrorAction SilentlyContinue

    Copy-Item (Join-Path $RepoRoot "LICENSE.txt") $StageDir -Force
    Copy-Item (Join-Path $RepoRoot "THIRD-PARTY-NOTICES.txt") $StageDir -Force
    if (Test-Path (Join-Path $RepoRoot "PRIVACY.md")) {
        Copy-Item (Join-Path $RepoRoot "PRIVACY.md") $StageDir -Force
    }
    Copy-Item (Join-Path $AssetsDir "*.png") $StageAssetsDir -Force

    # Render AppxManifest.xml BEFORE makepri.exe
    $manifestText = Get-Content -Path $ManifestTemplatePath -Raw -Encoding UTF8
    $manifestText = $manifestText.Replace("{{IDENTITY_NAME}}", $IdentityName)
    $manifestText = $manifestText.Replace("{{PUBLISHER}}", $Publisher)
    $manifestText = $manifestText.Replace("{{VERSION_4PART}}", $Version4Part)
    $manifestText = $manifestText.Replace("{{DISPLAY_NAME}}", $DisplayName)
    $manifestText = $manifestText.Replace("{{PUBLISHER_DISPLAY_NAME}}", $PublisherDisplayName)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $manifestOutPath = Join-Path $StageDir "AppxManifest.xml"
    [System.IO.File]::WriteAllText($manifestOutPath, $manifestText, $utf8NoBom)

    $stageSizeMb = [math]::Round(((Get-ChildItem -Path $StageDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB), 2)
    Write-Host "  Staged package payload: $stageSizeMb MB" -ForegroundColor Green

    if ($SkipPackage) {
        Write-Host "`n[3/4] -SkipPackage specified: skipping makepri / makeappx." -ForegroundColor Yellow
        return
    }

    Write-Host "`n[3/4] Indexing visual resources (makepri.exe)..." -ForegroundColor Yellow
    $makepri = Join-Path $sdkBin "makepri.exe"
    $priConfigPath = Join-Path $StageRoot "priconfig.xml"
    $priOutPath = Join-Path $StageDir "resources.pri"

    & $makepri createconfig /cf $priConfigPath /dq "lang-ko-KR_scale-100" /pv "10.0.0" /o
    if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed (exit $LASTEXITCODE)." }

    # Remove <autoResourcePackage> splitting so all scale/targetsize icons merge into one resources.pri for standalone MSIX
    [xml]$priXml = Get-Content -Path $priConfigPath -Raw -Encoding UTF8
    foreach ($node in @($priXml.SelectNodes("//packaging/autoResourcePackage"))) {
        [void]$node.ParentNode.RemoveChild($node)
    }
    $priXml.Save($priConfigPath)

    & $makepri new /pr $StageDir /cf $priConfigPath /mn $manifestOutPath /of $priOutPath /o
    if ($LASTEXITCODE -ne 0) { throw "makepri new failed (exit $LASTEXITCODE)." }

    Write-Host "`n[4/4] Packing MSIX (makeappx.exe)..." -ForegroundColor Yellow
    $makeappx = Join-Path $sdkBin "makeappx.exe"
    $msixFileName = if ($DevSign) { "WinHotKey-$Version-x64-dev.msix" } else { "WinHotKey-$Version-x64.msix" }
    $stagedMsix = Join-Path $StageOutDir $msixFileName

    & $makeappx pack /d $StageDir /p $stagedMsix /o
    if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed (exit $LASTEXITCODE)." }

    New-Item -ItemType Directory -Path $DistRoot -Force | Out-Null

    if ($DevSign) {
        Write-Host "`n[DevSign] Signing local test package with self-signed cert ($Publisher)..." -ForegroundColor Yellow
        $signtool = Join-Path $sdkBin "signtool.exe"
        if (-not (Test-Path $signtool)) { throw "signtool.exe not found in $sdkBin" }

        $cert = Get-ChildItem -Path Cert:\CurrentUser\My |
            Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(7) } |
            Sort-Object NotAfter -Descending |
            Select-Object -First 1

        if (-not $cert) {
            $cert = New-SelfSignedCertificate `
                -Type Custom `
                -Subject $Publisher `
                -KeyUsage DigitalSignature `
                -FriendlyName "WinHotKey Local MSIX Dev Cert" `
                -CertStoreLocation "Cert:\CurrentUser\My" `
                -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
                -NotAfter (Get-Date).AddYears(2)
        }

        & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $stagedMsix
        if ($LASTEXITCODE -ne 0) { throw "signtool sign failed (exit $LASTEXITCODE)." }

        $cerOutPath = Join-Path $DistRoot "WinHotKey-DevCert.cer"
        Export-Certificate -Cert $cert -FilePath $cerOutPath -Force | Out-Null
        Write-Host "  Dev certificate exported: $cerOutPath" -ForegroundColor DarkGray
    }

    $finalMsixPath = Join-Path $DistRoot $msixFileName
    Copy-Item $stagedMsix $finalMsixPath -Force
    $msixMb = [math]::Round((Get-Item $finalMsixPath).Length / 1MB, 2)
    Write-Host "  Created: $finalMsixPath ($msixMb MB)" -ForegroundColor Green
}
finally {
    if (Test-Path $StageRoot) {
        Remove-Item -Path $StageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    # Restore default net10.0-windows assets so IDE & dotnet test never hit NETSDK1005
    Write-Host "`nRestoring default net10.0-windows workspace assets..." -ForegroundColor DarkGray
    & $dotnetExe restore $SlnPath --nologo | Out-Null
}

Write-Host "`nDone!" -ForegroundColor Cyan
