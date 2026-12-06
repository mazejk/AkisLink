[CmdletBinding()]
param([string]$ExpectedSsid = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Runtime.ps1')
$saved = Get-AkisLinkSavedSettings
if ([string]::IsNullOrWhiteSpace($ExpectedSsid)) { $ExpectedSsid = [string]$saved.ssid }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList @('-NoProfile', '-NoExit', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $PSCommandPath + '"'), '-ExpectedSsid', ('"' + $ExpectedSsid + '"'))
    return
}
Write-Host 'Start Wi-Fi Direct sharing in AkisLink on the phone.'
Write-Host "Connecting to the saved $ExpectedSsid Wi-Fi profile..."
& netsh wlan connect ("name=" + $ExpectedSsid) | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Connect to the phone hotspot once using its displayed password, then retry.' }
$deadline = [DateTime]::UtcNow.AddSeconds(45)
do {
    $connected = [bool]((& netsh wlan show interfaces) | Select-String ('^\s*SSID\s*:\s*' + [regex]::Escape($ExpectedSsid) + '\s*$'))
    if (-not $connected) { Start-Sleep -Seconds 1 }
} until ($connected -or [DateTime]::UtcNow -ge $deadline)
if (-not $connected) { throw 'Hotspot not connected. Check phone sharing and the saved Wi-Fi password.' }
& (Join-Path $PSScriptRoot 'Connect-Hotspot.ps1') -ExpectedSsid $ExpectedSsid `
    -PhoneAddress ([string]$saved.phoneAddress) -Port ([int]$saved.port) `
    -InterfaceAlias ([string]$saved.interfaceAlias) -EnableIPv6:([bool]$saved.ipv6) `
    -DnsPreset ([string]$saved.dnsPreset) -CustomDohUrl ([string]$saved.customDohUrl) `
    -Mtu ([int]$saved.mtu) -BypassLan:([bool]$saved.bypassLan) -BlockQuic:([bool]$saved.blockQuic) `
    -DataSaver:([bool]$saved.dataSaver) -BypassApps ([string]$saved.bypassApps)
