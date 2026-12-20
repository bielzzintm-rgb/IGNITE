<#
.SYNOPSIS
    Authenticode signing & verification gate for IGNITE 6.0.4+ (docs/16_SIGNING.md, docs/WINDOWS11_SIGNING_GUIDE.md, AC36).
    Supports BOTH:
      A) Microsoft Artifact Signing (formerly Azure Trusted Signing) — recommended for instant Windows 11 Smart App Control
         & SmartScreen trust via -ArtifactSigningMetadata <path\to\metadata.json> (+ optional -ArtifactSigningDlib).
      B) Local/Hardware Token OV or EV Code Signing Certificate via -Thumbprint <SHA1>.

    Recommended two-stage production flow for Windows 11 Smart App Control (signs IGNITE.exe, Ignite.AdminBroker.exe,
    IGNITE_Setup_x64.exe AND Inno Setup's embedded unins000.exe):
      1) .\scripts\sign.ps1 -Stage AppBinaries -ArtifactSigningMetadata C:\keys\artifact_signing_metadata.json
      2) Compile installer\IGNITE.iss with ISCC.exe passing /DSIGN_TOOL_NAME=ignite /DMyAppPublisher="IGNITE Project" /S"ignite=..."
         (or run -Stage BuildSignedInstaller to let this script invoke ISCC.exe with SignedUninstaller=yes automatically!)
      3) .\scripts\sign.ps1 -VerifyOnly
#>
param(
    [Parameter(Mandatory=$false)]
    [string]$TargetDir = "artifacts",

    [Parameter(Mandatory=$false)]
    [ValidateSet("All", "AppBinaries", "Installer", "BuildSignedInstaller")]
    [string]$Stage = "All",

    [Parameter(Mandatory=$false)]
    [string]$Thumbprint = $env:IGNITE_CERT_THUMBPRINT,

    [Parameter(Mandatory=$false)]
    [string]$ArtifactSigningMetadata = $env:IGNITE_ARTIFACT_SIGNING_METADATA,

    [Parameter(Mandatory=$false)]
    [string]$ArtifactSigningDlib = $env:IGNITE_ARTIFACT_SIGNING_DLIB,

    [Parameter(Mandatory=$false)]
    [string]$PublisherDisplayName = "IGNITE Project",

    [Parameter(Mandatory=$false)]
    [string]$TimestampUrl = "",

    [switch]$VerifyOnly,
    [switch]$AllowUnsignedDevReport
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    $fromKit = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if ($fromKit) { return $fromKit }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

function Find-ArtifactSigningDlib([string]$ExplicitPath) {
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath) -and (Test-Path $ExplicitPath)) {
        return (Resolve-Path $ExplicitPath).Path
    }
    $searchRoots = @(
        (Join-Path $env:USERPROFILE ".nuget\packages\microsoft.trusted.signing.client"),
        (Join-Path $env:LOCALAPPDATA "Microsoft\MicrosoftArtifactSigningClientTools"),
        "C:\Program Files\Microsoft Artifact Signing",
        "C:\Program Files (x86)\Microsoft Artifact Signing"
    ) | Where-Object { Test-Path $_ }

    foreach ($root in $searchRoots) {
        $found = Get-ChildItem $root -Filter "Azure.CodeSigning.Dlib.dll" -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -like "*\x64\Azure.CodeSigning.Dlib.dll" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
        if ($found) { return $found }
    }
    return $null
}

function Find-Iscc {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$appTargets = @(
    (Join-Path $TargetDir "publish\win-x64\IGNITE.exe"),
    (Join-Path $TargetDir "publish\win-x64\Ignite.AdminBroker.exe")
)
$installerTarget = Join-Path $TargetDir "installer\IGNITE_Setup_x64.exe"
$allTargets = $appTargets + @($installerTarget)

$useArtifactSigning = -not [string]::IsNullOrWhiteSpace($ArtifactSigningMetadata)
$useLocalThumbprint = (-not $useArtifactSigning) -and (-not [string]::IsNullOrWhiteSpace($Thumbprint))

if ($VerifyOnly -or (-not $useArtifactSigning -and -not $useLocalThumbprint)) {
    $targetsToCheck = switch ($Stage) {
        "AppBinaries" { $appTargets }
        "Installer" { @($installerTarget) }
        default { $allTargets }
    }
    $missing = $targetsToCheck | Where-Object { -not (Test-Path $_) }
    if ($missing.Count -gt 0) {
        Write-Error ("Missing required artifact(s): " + ($missing -join ", "))
        exit 1
    }

    $signTool = Find-SignTool
    if ($signTool) { Write-Output "SignTool: $signTool" }
    else { Write-Output "SignTool: not installed (using Windows Get-AuthenticodeSignature verification)" }

    $allValid = $true
    foreach ($file in $targetsToCheck) {
        $sig = Get-AuthenticodeSignature -FilePath $file
        $signer = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { "UNSIGNED" }
        $hasTimestamp = $null -ne $sig.TimeStamperCertificate
        Write-Output ("VERIFY | {0} | Status={1} | Timestamp={2} | Signer={3}" -f (Split-Path $file -Leaf), $sig.Status, $hasTimestamp, $signer)
        if ($sig.Status -ne "Valid" -or -not $hasTimestamp) {
            $allValid = $false
        }
    }

    if (-not $allValid) {
        Write-Warning "One or more artifacts are NOT validly Authenticode-signed with RFC3161 timestamp. Windows 11 Smart App Control & public release remain BLOCKED (AC36). See docs/WINDOWS11_SIGNING_GUIDE.md."
        if ($AllowUnsignedDevReport) { exit 0 }
        exit 1
    }
    Write-Output "PASS: All required artifacts have valid Authenticode signatures and RFC3161 timestamps."
    exit 0
}

$signTool = Find-SignTool
if (-not $signTool) {
    Write-Error "SignTool (x64) not found. Install Windows 10/11 SDK (Signing Tools) before signing."
    exit 1
}
Write-Output "SignTool: $signTool"

$effectiveTimestamp = if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) {
    $TimestampUrl
} elseif ($useArtifactSigning) {
    "http://timestamp.acs.microsoft.com"
} else {
    "https://timestamp.digicert.com"
}

$resolvedMetadata = $null
$resolvedDlib = $null
if ($useArtifactSigning) {
    if (-not (Test-Path $ArtifactSigningMetadata)) {
        Write-Error "Artifact Signing metadata.json not found: $ArtifactSigningMetadata"
        exit 1
    }
    $resolvedMetadata = (Resolve-Path $ArtifactSigningMetadata).Path
    $resolvedDlib = Find-ArtifactSigningDlib $ArtifactSigningDlib
    if (-not $resolvedDlib) {
        Write-Error "Azure.CodeSigning.Dlib.dll (x64) not found. Install NuGet package Microsoft.Trusted.Signing.Client or pass -ArtifactSigningDlib."
        exit 1
    }
    Write-Output "Mode: Microsoft Artifact Signing (Trusted Signing)"
    Write-Output "Dlib: $resolvedDlib"
    Write-Output "Metadata: $resolvedMetadata"
    Write-Output "Timestamp: $effectiveTimestamp"
} else {
    Write-Output "Mode: Local/Token Authenticode Certificate (Thumbprint)"
    Write-Output "Timestamp: $effectiveTimestamp"
}

function Invoke-SignFile([string]$FilePath) {
    if (-not (Test-Path $FilePath)) { throw "Target file not found: $FilePath" }
    Write-Output "Signing $FilePath ..."
    if ($useArtifactSigning) {
        & $signTool sign /v /fd SHA256 /tr $effectiveTimestamp /td SHA256 /dlib $resolvedDlib /dmdf $resolvedMetadata $FilePath
    } else {
        & $signTool sign /v /fd SHA256 /tr $effectiveTimestamp /td SHA256 /sha1 $Thumbprint $FilePath
    }
    if ($LASTEXITCODE -ne 0) { throw "SignTool sign failed for $FilePath" }

    & $signTool verify /pa /all /v $FilePath
    if ($LASTEXITCODE -ne 0) { throw "SignTool verify failed for $FilePath" }
}

if ($Stage -eq "AppBinaries" -or $Stage -eq "All" -or $Stage -eq "BuildSignedInstaller") {
    foreach ($f in $appTargets) { Invoke-SignFile $f }
}

if ($Stage -eq "BuildSignedInstaller") {
    $iscc = Find-Iscc
    if (-not $iscc) { throw "ISCC.exe (Inno Setup 6) not found." }
    $issPath = Join-Path (Split-Path $PSScriptRoot -Parent) "installer\IGNITE.iss"
    if (-not (Test-Path $issPath)) { throw "Installer script not found: $issPath" }

    $signToolCmd = if ($useArtifactSigning) {
        "`"$signTool`" sign /v /fd SHA256 /tr $effectiveTimestamp /td SHA256 /dlib `"$resolvedDlib`" /dmdf `"$resolvedMetadata`" `$f"
    } else {
        "`"$signTool`" sign /v /fd SHA256 /tr $effectiveTimestamp /td SHA256 /sha1 $Thumbprint `$f"
    }
    Write-Output "Compiling signed installer (with SignedUninstaller=yes for Windows 11 Smart App Control)..."
    & $iscc "/DSIGN_TOOL_NAME=ignite" "/DMyAppPublisher=$PublisherDisplayName" "/Signite=$signToolCmd" $issPath
    if ($LASTEXITCODE -ne 0) { throw "ISCC signed compilation failed." }

    & $signTool verify /pa /all /v $installerTarget
    if ($LASTEXITCODE -ne 0) { throw "SignTool verify failed for $installerTarget" }
} elseif ($Stage -eq "Installer" -or $Stage -eq "All") {
    Invoke-SignFile $installerTarget
}

Write-Output "PASS: Signing stage '$Stage' completed and verified with RFC3161 timestamp."
