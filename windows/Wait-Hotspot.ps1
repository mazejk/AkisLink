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
$runtime = Get-SplitWireRuntime
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
$log = Join-Path $runtime 'waiting-client.log'
$cancel = Join-Path $runtime 'waiting-stop'
$wlanPattern = '^\s*SSID\s*:\s*' + [regex]::Escape($ExpectedSsid) + '\s*$'
try {
    if (Test-Path -LiteralPath $cancel) { Remove-Item -LiteralPath $cancel }
    "Waiting up to ten minutes for $ExpectedSsid..." | Set-Content -LiteralPath $log
    Write-Host "Waiting for $ExpectedSsid. Now start the phone hotspot and connect this PC to it."
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    do {
        if (Test-Path -LiteralPath $cancel) { 'Waiting cancelled.' | Add-Content -LiteralPath $log; return }
        $connected = [bool]((& netsh wlan show interfaces) | Select-String $wlanPattern)
        if (-not $connected) { Start-Sleep -Seconds 2 }
    } until ($connected -or [DateTime]::UtcNow -ge $deadline)
    if (-not $connected) { throw 'No hotspot connection detected; no routes activated.' }
    # Allow the phone proxy and Wi-Fi address to finish coming up.
    Start-Sleep -Seconds 3
    if (Test-Path -LiteralPath $cancel) { return }
    Write-Host 'Hotspot detected. Starting internet routing...'
    & (Join-Path $PSScriptRoot 'Connect-Hotspot.ps1') -ExpectedSsid $ExpectedSsid `
        -PhoneAddress ([string]$saved.phoneAddress) -Port ([int]$saved.port) `
        -InterfaceAlias ([string]$saved.interfaceAlias) -EnableIPv6:([bool]$saved.ipv6) `
        -DnsPreset ([string]$saved.dnsPreset) -CustomDohUrl ([string]$saved.customDohUrl) `
        -Mtu ([int]$saved.mtu) -BypassLan:([bool]$saved.bypassLan) -BlockQuic:([bool]$saved.blockQuic) `
        -DataSaver:([bool]$saved.dataSaver) -BypassApps ([string]$saved.bypassApps) *> $log
} catch {
    $_ | Out-String | Add-Content -LiteralPath $log
}
