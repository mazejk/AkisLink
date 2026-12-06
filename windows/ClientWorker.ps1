param([Parameter(Mandatory=$true)][string]$SettingsPath)
$ErrorActionPreference = 'Stop'
if (-not ('SplitWireNative.ClientIdentity' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'ClientIdentity.cs')
}
. (Join-Path $PSScriptRoot 'Runtime.ps1')
$runtime = Get-SplitWireRuntime
$log = Join-Path $runtime 'desktop-client.log'
$cancel = Join-Path $runtime 'waiting-stop'
. (Join-Path $PSScriptRoot 'SessionState.ps1')

function Test-SsidConnected([string]$Ssid) {
    $wlanList = @([SplitWireNative.ClientIdentity]::GetWifiInterfaces())
    if ($wlanList.Count -gt 0) {
        return [bool]($wlanList | Where-Object { $_.IsConnected -and $_.Ssid -eq $Ssid })
    }
    $wlanPattern = '^\s*SSID\s*:\s*' + [regex]::Escape($Ssid) + '\s*$'
    return [bool]((& netsh wlan show interfaces) | Select-String $wlanPattern)
}

$workerMutex = [Threading.Mutex]::new($false, 'Local\SplitWireHotspotWorker')
$workerLocked = $false
try { $workerLocked = $workerMutex.WaitOne(0) }
catch [Threading.AbandonedMutexException] { $workerLocked = $true }
if (-not $workerLocked) { Set-ClientState 'FAILED' 'CLIENT_ALREADY_RUNNING'; $workerMutex.Dispose(); return }
$stage = 'SETTINGS_INVALID'
try {
    $settings = Get-Content -LiteralPath $SettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $mode = if ($settings.connectionMode -eq 'usb') { 'usb' } else { 'wifi' }
    $adbPath = if ($settings.adbPath) { [string]$settings.adbPath } else { '' }
    if (Test-Path -LiteralPath $cancel) { Remove-Item -LiteralPath $cancel }

    if ($mode -eq 'usb') {
        $stage = 'ADB_MISSING'
        $adbExe = Resolve-AdbExecutable $adbPath
        if (-not $adbExe) { throw 'adb.exe not found. Install Android platform-tools or set the ADB path in Settings.' }
        $stage = 'USB_NO_DEVICE'
        Set-ClientState 'WAIT_USB'
        'Waiting for authorized USB phone. Plug in the USB cable and enable USB Cable sharing in AkisLink on your phone.' | Set-Content -LiteralPath $log
        $deadline = [DateTime]::UtcNow.AddMinutes(10)
        do {
            if (Test-Path -LiteralPath $cancel) { Set-ClientState 'STOPPED'; return }
            $state = (& $adbExe get-state 2>$null | Out-String).Trim()
            $connected = ($LASTEXITCODE -eq 0 -and $state -eq 'device')
            if (-not $connected) { Start-Sleep -Seconds 2 }
        } until ($connected -or [DateTime]::UtcNow -ge $deadline)
        if (-not $connected) { throw 'No authorized USB phone detected within ten minutes. Click Connect to retry.' }
        if (Test-Path -LiteralPath $cancel) { Set-ClientState 'STOPPED'; return }
    } else {
        if ([string]::IsNullOrWhiteSpace($settings.ssid) -or [Text.Encoding]::UTF8.GetByteCount($settings.ssid) -gt 32 -or $settings.ssid -match '[\x00-\x1f]') {
            throw 'Enter the Wi-Fi name displayed on the phone.'
        }
        $stage = 'WIFI_TIMEOUT'
        Set-ClientState 'WAIT_WIFI'
        'Waiting for phone Wi-Fi. Join the selected hotspot in Windows Wi-Fi settings.' | Set-Content -LiteralPath $log
        if (-not (Test-SsidConnected $settings.ssid)) {
            & netsh wlan connect ("name=" + $settings.ssid) *> $null
        }
        $deadline = [DateTime]::UtcNow.AddMinutes(10)
        do {
            if (Test-Path -LiteralPath $cancel) { Set-ClientState 'STOPPED'; return }
            $connected = Test-SsidConnected $settings.ssid
            if (-not $connected) { Start-Sleep -Seconds 2 }
        } until ($connected -or [DateTime]::UtcNow -ge $deadline)
        if (-not $connected) { throw 'Phone Wi-Fi was not connected within ten minutes. Click Connect to retry.' }
        Start-Sleep -Seconds 3
        if (Test-Path -LiteralPath $cancel) { Set-ClientState 'STOPPED'; return }
    }

    $stage = 'ROUTING_FAILED'
    $dnsPreset = if ($settings.dnsPreset) { [string]$settings.dnsPreset } else { 'cloudflare' }
    $customDohUrl = if ($settings.customDohUrl) { [string]$settings.customDohUrl } else { '' }
    $mtu = if ($settings.mtu) { [int]$settings.mtu } else { 1400 }
    $bypassLan = if ($null -ne $settings.bypassLan) { [bool]$settings.bypassLan } else { $true }
    $blockQuic = if ($null -ne $settings.blockQuic) { [bool]$settings.blockQuic } else { $false }
    $dataSaver = if ($null -ne $settings.dataSaver) { [bool]$settings.dataSaver } else { $true }
    $bypassApps = if ($settings.bypassApps) { [string]$settings.bypassApps } else { '' }
    $interfaceAlias = if ($settings.interfaceAlias) { [string]$settings.interfaceAlias } else { 'Auto' }
    & (Join-Path $PSScriptRoot 'Connect-Hotspot.ps1') -ConnectionMode $mode -AdbPath $adbPath `
        -ExpectedSsid $settings.ssid `
        -PhoneAddress $settings.phoneAddress -Port ([int]$settings.port) `
        -InterfaceAlias $interfaceAlias -DnsPreset $dnsPreset -CustomDohUrl $customDohUrl `
        -Mtu $mtu -BypassLan:$bypassLan -BlockQuic:$blockQuic `
        -DataSaver:$dataSaver -BypassApps $bypassApps `
        -EnableIPv6:([bool]$settings.ipv6) *> $log
} catch {
    ('Could not connect: ' + $_.Exception.Message) | Set-Content -LiteralPath $log
    $lastState = $null
    try { $lastState = Get-Content -LiteralPath (Join-Path $runtime 'session-state.json') -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
    if ($lastState.phase -ne 'FAILED') { Set-ClientState 'FAILED' $stage }
} finally {
    $workerMutex.ReleaseMutex()
    $workerMutex.Dispose()
}
