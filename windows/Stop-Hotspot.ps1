$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Runtime.ps1')
$runtime = Get-SplitWireRuntime
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
Set-Content -LiteralPath (Join-Path $runtime 'stop-request') -Value 'Stop requested' -Encoding ascii
Set-Content -LiteralPath (Join-Path $runtime 'waiting-stop') -Value 'Waiting cancelled' -Encoding ascii
Write-Output 'Stop requested. The client will close its temporary routing session within two seconds.'
$clientPidPath = Join-Path $runtime 'client.pid'
if (-not (Test-Path -LiteralPath $clientPidPath)) { return }
$ownedPid = 0
if (-not [int]::TryParse((Get-Content -LiteralPath $clientPidPath -Raw).Trim(), [ref]$ownedPid) -or $ownedPid -le 0) {
    throw 'Invalid client PID file.'
}
Start-Sleep -Seconds 3
$ownedClient = Get-Process -Id $ownedPid -ErrorAction SilentlyContinue
if (-not $ownedClient) { return }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $PSCommandPath + '"'))
    return
}
$expectedBinary = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'bin\sing-box.exe'))
if (-not [string]::Equals($ownedClient.Path, $expectedBinary, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Recorded PID does not belong to this hotspot client; no process was terminated.'
}
Stop-Process -Id $ownedPid -ErrorAction Stop
$ownedClient.WaitForExit()
Remove-Item -LiteralPath $clientPidPath -ErrorAction SilentlyContinue
Write-Output 'Stopped the recorded hotspot client after its controller exited.'
