[CmdletBinding()]
param([string]$ExpectedSsid = 'DIRECT-SW-SplitWire')
$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    # This wrapper accepts only the fixed hotspot SSID; advanced options use Connect directly.
    if ($ExpectedSsid -ne 'DIRECT-SW-SplitWire') { throw 'Use Administrator PowerShell for a custom SSID.' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList @('-NoProfile', '-NoExit', '-File', ('"' + $PSCommandPath + '"'))
    return
}
Write-Host 'Start Wi-Fi Direct sharing in SplitWire Hotspot on the phone.'
Write-Host 'Connecting to the saved DIRECT-SW-SplitWire Wi-Fi profile...'
& netsh wlan connect name=$ExpectedSsid | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Connect to the phone hotspot once using its displayed password, then retry.' }
$deadline = [DateTime]::UtcNow.AddSeconds(45)
do {
    $connected = [bool]((& netsh wlan show interfaces) | Select-String ('^\s*SSID\s*:\s*' + [regex]::Escape($ExpectedSsid) + '\s*$'))
    if (-not $connected) { Start-Sleep -Seconds 1 }
} until ($connected -or [DateTime]::UtcNow -ge $deadline)
if (-not $connected) { throw 'Hotspot not connected. Check phone sharing and the saved Wi-Fi password.' }
& (Join-Path $PSScriptRoot 'Connect-Hotspot.ps1') -ExpectedSsid $ExpectedSsid
