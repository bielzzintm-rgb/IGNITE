<#
.SYNOPSIS
    Authenticode signing and strict verification gate for IGNITE 3.1 (docs/16_SIGNING.md, AC36).
    Two-stage production flow:
      1) Sign publish\win-x64\IGNITE.exe and Ignite.AdminBroker.exe BEFORE compiling Inno Setup.
      2) Compile installer\IGNITE.iss -> artifacts\installer\IGNITE_Setup_x64.exe.
      3) Sign IGNITE_Setup_x64.exe and run -VerifyOnly (exits non-zero if any binary is missing, invalid, or lacks RFC3161 timestamp).
    Pass -AllowUnsignedDevReport ONLY for transparent local dev-channel reporting.
#>
param(
    [Parameter(Mandatory=$false)]
    [string]$TargetDir = "artifacts",

    [Parameter(Mandatory=$false)]
    [string]$Thumbprint = $env:IGNITE_CERT_THUMBPRINT,

    [Parameter(Mandatory=$false)]
    [string]$TimestampUrl = "https://timestamp.digicert.com",

    [switch]$VerifyOnly,
    [switch]$AllowUnsignedDevReport
)

$ErrorActionPreference = "Stop"

$signTool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $signTool) {
    Write-Error "SignTool (x64) not found in Windows Kits 10."
    exit 1
}

Write-Output "SignTool: $signTool"

$requiredTargets = @(
    (Join-Path $TargetDir "publish\win-x64\IGNITE.exe"),
    (Join-Path $TargetDir "publish\win-x64\Ignite.AdminBroker.exe"),
    (Join-Path $TargetDir "installer\IGNITE_Setup_x64.exe")
)

$missing = $requiredTargets | Where-Object { -not (Test-Path $_) }
if ($missing.Count -gt 0) {
    Write-Error ("Missing required artifact(s): " + ($missing -join ", "))
    exit 1
}

if ($VerifyOnly -or [string]::IsNullOrWhiteSpace($Thumbprint)) {
    $allValid = $true
    foreach ($file in $requiredTargets) {
        $sig = Get-AuthenticodeSignature -FilePath $file
        $signer = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { "UNSIGNED" }
        $hasTimestamp = $null -ne $sig.TimeStamperCertificate
        Write-Output ("VERIFY | {0} | Status={1} | Timestamp={2} | Signer={3}" -f (Split-Path $file -Leaf), $sig.Status, $hasTimestamp, $signer)
        if ($sig.Status -ne "Valid" -or -not $hasTimestamp) {
            $allValid = $false
        }
    }

    if (-not $allValid) {
        Write-Warning "One or more artifacts are NOT validly Authenticode-signed with RFC3161 timestamp. Public release remains BLOCKED (AC36)."
        if ($AllowUnsignedDevReport) {
            exit 0
        }
        exit 1
    }
    Write-Output "PASS: All required artifacts have valid Authenticode signatures and RFC3161 timestamps."
    exit 0
}

foreach ($file in $requiredTargets) {
    Write-Output "Signing $file ..."
    & $signTool sign /fd SHA256 /tr $TimestampUrl /td SHA256 /sha1 $Thumbprint /v $file
    if ($LASTEXITCODE -ne 0) { throw "SignTool sign failed for $file" }

    & $signTool verify /pa /all /v $file
    if ($LASTEXITCODE -ne 0) { throw "SignTool verify failed for $file" }
}
Write-Output "All targets signed and verified with HTTPS RFC3161 timestamp."
