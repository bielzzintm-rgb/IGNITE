# Run only on an authorized, isolated Windows runner after source/MSBuild/test review. This wrapper does not intentionally mutate power/drivers/apps or publish; build and tests execute repo code.
[CmdletBinding()]
param(
  [Parameter(Mandatory)][string]$Solution,
  [Parameter(Mandatory)][string]$EvidenceDirectory,
  [Parameter(Mandatory)][string]$ReadOnlyTestFilter,
  [switch]$ReviewedSourceAndIsolatedRunner
)
$ErrorActionPreference = 'Stop'
if (-not $ReviewedSourceAndIsolatedRunner) { throw 'Review source, targets and tests; confirm isolated authorized runner first' }
if ([string]::IsNullOrWhiteSpace($ReadOnlyTestFilter)) { throw 'Supply a reviewed read-only test filter; verify discovered TRX counts' }
if ([System.Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Windows runner required' }
$solutionPath = (Resolve-Path -LiteralPath $Solution).Path
if ([IO.Path]::GetExtension($solutionPath) -notin '.sln','.slnx','.csproj') { throw 'Pass a solution/project' }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install approved .NET SDK 10 first' }
$base = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$evidence = New-Item -ItemType Directory -Force -Path $EvidenceDirectory
$evidence = $evidence.FullName
function Invoke-Logged([string]$Name, [string[]]$Arguments) {
  $log = Join-Path $evidence "$Name.log"
  & dotnet @Arguments 2>&1 | Tee-Object -FilePath $log
  if ($LASTEXITCODE -ne 0) { throw "$Name failed: $LASTEXITCODE; inspect $log" }
}
Start-Transcript -Path (Join-Path $evidence 'run.log')
try {
  Invoke-Logged 'sdk' @('--info')
  Invoke-Logged 'reference-contracts' @('run','--project',(Join-Path $base 'reference/Contracts31/Contracts31.csproj'),'-c','Release')
  Invoke-Logged 'reference-frames' @('run','--project',(Join-Path $base 'reference/FrameMath/FrameMath.csproj'),'-c','Release')
  Push-Location (Split-Path -Parent $solutionPath)
  try {
    if (Get-Command git -ErrorAction SilentlyContinue) {
      & git rev-parse HEAD 2>&1 | Out-File (Join-Path $evidence 'commit.txt')
      & git status --short 2>&1 | Out-File (Join-Path $evidence 'status.txt')
    }
    Get-ComputerInfo -Property OsName,OsVersion,OsBuildNumber,OsArchitecture | ConvertTo-Json | Out-File (Join-Path $evidence 'windows.json')
    # Locked restore refuses unresolved dependency versions; set lockfiles in real repo first.
    Invoke-Logged 'restore' @('restore',$solutionPath,'--locked-mode')
    Invoke-Logged 'build' @('build',$solutionPath,'-c','Release','--no-restore','-warnaserror')
    Invoke-Logged 'tests' @('test',$solutionPath,'-c','Release','--no-build','--no-restore','--filter',$ReadOnlyTestFilter,'--logger','trx','--results-directory',(Join-Path $evidence 'trx'))
  } finally { Pop-Location }
  'Build/test command exit codes not evidence of hardware, UI, signing, test discovery or release approval. Inspect logs, TRX counts and docs/33.' | Set-Content (Join-Path $evidence 'READ_ME.txt')
} finally { Stop-Transcript }
