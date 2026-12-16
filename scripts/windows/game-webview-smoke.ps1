# Runs the Windows in-game web layer's smoke probe on this desktop and prints
# its log. The probe stands in for ADOFAI: it loads ElementGameWebView.dll and
# checks composed screen pixels and real clicks, so it needs a session with a
# desktop (GitHub's Windows runner has one; an SSH session does not).
# Build first: scripts/windows/game-webview.ps1 -Source native/game-webview -Output <Build>
param(
  [Parameter(Mandatory = $true)] [string] $Build,
  [string] $Shots = '',
  [int] $TimeoutSeconds = 300
)
$ErrorActionPreference = 'Stop'

$log = Join-Path $Build 'smoke.log'
Remove-Item $log -ErrorAction SilentlyContinue
$arguments = '"' + (Join-Path $Build 'ElementGameWebView.dll') + '" "' + $log + '"'
if ($Shots) {
  New-Item -ItemType Directory -Force $Shots | Out-Null
  $arguments += ' "' + $Shots + '"'
}
$probe = Start-Process (Join-Path $Build 'ElementGameWebViewSmoke.exe') -ArgumentList $arguments -PassThru
# Reading the handle now keeps ExitCode available after the probe exits.
$null = $probe.Handle
$finished = $probe.WaitForExit($TimeoutSeconds * 1000)
if (-not $finished) { $probe.Kill() }
if (Test-Path $log) { Get-Content $log -Encoding UTF8 } else { 'The smoke probe wrote no log.' }
if (-not $finished) { throw "The smoke probe did not finish within $TimeoutSeconds seconds." }
if ($probe.ExitCode -ne 0) { throw "The smoke probe failed with exit code $($probe.ExitCode)." }
'The Windows in-game web layer passed the smoke probe.'
