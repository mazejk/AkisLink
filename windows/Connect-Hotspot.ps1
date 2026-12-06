[CmdletBinding()]
param(
    [string]$PhoneAddress = '192.168.49.1',
    [ValidateRange(1,65535)][int]$Port = 1080,
    [string]$InterfaceAlias = '',
    [string]$ExpectedSsid = 'DIRECT-AL-AkisLink',
    [ValidateSet('cloudflare','google','quad9','adguard','udp','custom')][string]$DnsPreset = 'cloudflare',
    [string]$CustomDohUrl = '',
    [ValidateRange(1280,1500)][int]$Mtu = 1400,
    [switch]$BypassLan,
    [switch]$BlockQuic,
    [switch]$EnableIPv6,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
if (-not ('SplitWireNative.ClientIdentity' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'ClientIdentity.cs')
}
. (Join-Path $PSScriptRoot 'SessionState.ps1')
. (Join-Path $PSScriptRoot 'Runtime.ps1')

function Resolve-WifiAdapter([string]$PreferredAlias, [string]$TargetSsid) {
    $adapters = @(Get-NetAdapter -ErrorAction SilentlyContinue)
    $wlanList = @([SplitWireNative.ClientIdentity]::GetWifiInterfaces())

    if (-not [string]::IsNullOrWhiteSpace($PreferredAlias) -and $PreferredAlias -ne 'Auto') {
        $exact = $adapters | Where-Object { $_.Name -eq $PreferredAlias } | Select-Object -First 1
        if ($exact) { return $exact }
    }

    # Prefer the Wi-Fi adapter already connected to the target hotspot SSID.
    if ($TargetSsid) {
        foreach ($w in $wlanList) {
            if ($w.IsConnected -and $w.Ssid -eq $TargetSsid) {
                $matched = $adapters | Where-Object { [Guid]::Parse($_.InterfaceGuid) -eq $w.InterfaceGuid } | Select-Object -First 1
                if ($matched) { return $matched }
            }
        }
    }

    # Next, prefer any active Wi-Fi adapter reported by WLAN API.
    foreach ($w in $wlanList) {
        $matched = $adapters | Where-Object { [Guid]::Parse($_.InterfaceGuid) -eq $w.InterfaceGuid } | Select-Object -First 1
        if ($matched -and $matched.Status -eq 'Up') { return $matched }
    }
    foreach ($w in $wlanList) {
        $matched = $adapters | Where-Object { [Guid]::Parse($_.InterfaceGuid) -eq $w.InterfaceGuid } | Select-Object -First 1
        if ($matched) { return $matched }
    }

    # Last fallback for check-only / headless environments without WLAN service.
    $fallback = $adapters | Where-Object { $_.Name -eq 'Wi-Fi' -or $_.InterfaceDescription -match 'Wi-Fi|Wireless|WLAN' } | Select-Object -First 1
    if ($fallback) { return $fallback }
    return $null
}

function Build-DnsServers([string]$Preset, [string]$CustomUrl) {
    switch ($Preset) {
        'google' {
            return @(@{
                type='https'; tag='mobile-dns'; server='8.8.8.8'; server_port=443
                path='/dns-query'; tls=@{ enabled=$true; server_name='dns.google' }
                detour='phone'
            })
        }
        'quad9' {
            return @(@{
                type='https'; tag='mobile-dns'; server='9.9.9.9'; server_port=443
                path='/dns-query'; tls=@{ enabled=$true; server_name='dns.quad9.net' }
                detour='phone'
            })
        }
        'adguard' {
            return @(@{
                type='https'; tag='mobile-dns'; server='94.140.14.14'; server_port=443
                path='/dns-query'; tls=@{ enabled=$true; server_name='dns.adguard-dns.com' }
                detour='phone'
            })
        }
        'udp' {
            return @(@{
                type='udp'; tag='mobile-dns'; server='1.1.1.1'; server_port=53
                detour='phone'
            })
        }
        'custom' {
            $uri = $null
            if (-not [Uri]::TryCreate($CustomUrl, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https' -or [string]::IsNullOrWhiteSpace($uri.Host)) {
                throw 'Custom DoH URL must be a valid https:// address.'
            }
            $dohPath = if ([string]::IsNullOrWhiteSpace($uri.AbsolutePath) -or $uri.AbsolutePath -eq '/') { '/dns-query' } else { $uri.AbsolutePath }
            $dohPort = if ($uri.IsDefaultPort) { 443 } else { $uri.Port }
            $hostIp = $null
            $isIp = [Net.IPAddress]::TryParse($uri.Host, [ref]$hostIp)
            $tlsCfg = if ($isIp) { @{ enabled=$true } } else { @{ enabled=$true; server_name=$uri.Host } }
            $primary = @{
                type='https'; tag='mobile-dns'; server=$uri.Host; server_port=$dohPort
                path=$dohPath; tls=$tlsCfg
                detour='phone'
            }
            if ($isIp) {
                return @($primary)
            }
            $primary['domain_resolver'] = 'bootstrap-dns'
            $bootstrap = @{
                type='udp'; tag='bootstrap-dns'; server='1.1.1.1'; server_port=53
                detour='phone'
            }
            return @($primary, $bootstrap)
        }
        default {
            return @(@{
                type='https'; tag='mobile-dns'; server='1.1.1.1'; server_port=443
                path='/dns-query'; tls=@{ enabled=$true; server_name='cloudflare-dns.com' }
                detour='phone'
            })
        }
    }
}

$sessionMutex = $null
$sessionLocked = $false
if (-not $CheckOnly) {
    $sessionMutex = [Threading.Mutex]::new($false, 'Local\SplitWireHotspotClient')
    try { $sessionLocked = $sessionMutex.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $sessionLocked = $true }
    if (-not $sessionLocked) {
        $sessionMutex.Dispose()
        Set-ClientState 'FAILED' 'CLIENT_ALREADY_RUNNING'
        Write-Output 'Hotspot routing is already running. Use Stop Hotspot.cmd to stop it.'
        return
    }
}
try {
$binary = Join-Path $PSScriptRoot 'bin\sing-box.exe'
$runtime = Get-SplitWireRuntime
$parsedAddress = $null
if (-not [Net.IPAddress]::TryParse($PhoneAddress, [ref]$parsedAddress) -or
    $parsedAddress.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) {
    throw 'PhoneAddress must be the IPv4 address displayed by the Android app.'
}
if (-not (Test-Path -LiteralPath $binary)) { throw 'Missing windows/bin/sing-box.exe.' }

$resolvedAdapter = Resolve-WifiAdapter $InterfaceAlias $ExpectedSsid
$effectiveAlias = if ($resolvedAdapter) { $resolvedAdapter.Name } elseif (-not [string]::IsNullOrWhiteSpace($InterfaceAlias) -and $InterfaceAlias -ne 'Auto') { $InterfaceAlias } else { 'Wi-Fi' }
$effectiveGuid = if ($resolvedAdapter) { [Guid]::Parse($resolvedAdapter.InterfaceGuid) } else { [Guid]::Empty }

New-Item -ItemType Directory -Path $runtime -Force | Out-Null
$configPath = Join-Path $runtime 'hotspot.json'
$stopRequest = Join-Path $runtime 'stop-request'
$clientPidPath = Join-Path $runtime 'client.pid'

$excludeAddresses = [Collections.Generic.List[string]]::new()
$excludeAddresses.Add("$PhoneAddress/32")
if ($BypassLan) {
    $excludeAddresses.Add('10.0.0.0/8')
    $excludeAddresses.Add('192.168.0.0/16')
    $excludeAddresses.Add('169.254.0.0/16')
}

$routeRules = [Collections.Generic.List[object]]::new()
$routeRules.Add(@{ action = 'sniff' })
$routeRules.Add(@{ protocol = 'dns'; action = 'hijack-dns' })
if ($BlockQuic) {
    $routeRules.Add(@{ protocol = 'quic'; action = 'reject' })
}

$dnsServers = Build-DnsServers $DnsPreset $CustomDohUrl
$config = [ordered]@{
    log = @{ level = 'warn'; timestamp = $true }
    dns = @{
        servers = @($dnsServers)
        final = 'mobile-dns'
        strategy = $(if ($EnableIPv6) { 'prefer_ipv4' } else { 'ipv4_only' })
    }
    inbounds = @(@{
        type='tun'; tag='pc'; interface_name='AkisLinkHotspot'
        address=@('172.28.239.1/30', 'fdfe:dcba:9876::1/126')
        mtu=$Mtu; auto_route=$true; strict_route=$true; stack='mixed'
        route_exclude_address=@($excludeAddresses)
    })
    outbounds = @(@{
        type='socks'; tag='phone'; server=$PhoneAddress; server_port=$Port
        version='5'; bind_interface=$effectiveAlias
    })
    route = @{
        rules=@($routeRules)
        final='phone'; auto_detect_interface=$true
    }
}
# Windows PowerShell 5.1's utf8 adds a BOM, which sing-box rejects as JSON.
[IO.File]::WriteAllText($configPath, ($config | ConvertTo-Json -Depth 12), [Text.UTF8Encoding]::new($false))
& $binary check -c $configPath
if ($LASTEXITCODE -ne 0) { throw 'Client configuration validation failed.' }
if ($CheckOnly) { Write-Output 'Client configuration valid. No routes or DNS settings changed.'; return }
Set-ClientState 'STARTING'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in an Administrator PowerShell window; the temporary TUN adapter requires it.'
}
function Get-HotspotLinkState {
    $adapter = Get-NetAdapter -Name $effectiveAlias -ErrorAction SilentlyContinue
    if (-not $adapter -or $adapter.Status -ne 'Up') { return 'DISCONNECTED' }
    $wlanList = @([SplitWireNative.ClientIdentity]::GetWifiInterfaces())
    if ($wlanList.Count -gt 0) {
        $match = if ($effectiveGuid -ne [Guid]::Empty) {
            $wlanList | Where-Object { $_.InterfaceGuid -eq $effectiveGuid } | Select-Object -First 1
        } else {
            $wlanList | Select-Object -First 1
        }
        if (-not $match -or -not $match.IsConnected) { return 'DISCONNECTED' }
        if ($match.Ssid -eq $ExpectedSsid) { return 'CONNECTED' }
        return 'DIFFERENT_SSID'
    }
    # Fallback to netsh only if WLAN API returned nothing.
    $wlan = & netsh wlan show interfaces
    if ($wlan | Select-String ('^\s*SSID\s*:\s*' + [regex]::Escape($ExpectedSsid) + '\s*$')) { return 'CONNECTED' }
    if ($wlan | Select-String '^\s*SSID\s*:\s*\S+') { return 'DIFFERENT_SSID' }
    return 'DISCONNECTED'
}
if ((Get-HotspotLinkState) -ne 'CONNECTED') { throw "Connect Wi-Fi ($effectiveAlias) to $ExpectedSsid first." }
$probe = [Net.Sockets.TcpClient]::new()
try {
    $connect = $probe.ConnectAsync($PhoneAddress, $Port)
    if (-not $connect.Wait(3000) -or -not $probe.Connected) { Set-ClientState 'FAILED' 'PHONE_UNREACHABLE'; throw 'Phone proxy is unreachable.' }
    $probe.ReceiveTimeout=3000; $probe.SendTimeout=3000
    $stream=$probe.GetStream(); $greeting=[byte[]]@(5,1,0);$stream.Write($greeting,0,3)
    if ($stream.ReadByte() -ne 5 -or $stream.ReadByte() -ne 0) { Set-ClientState 'FAILED' 'PHONE_NOT_READY'; throw 'Phone SOCKS forwarding is not ready.' }
} finally { $probe.Dispose() }
$client = $null
$engineFailed = $false
try {
    if (Test-Path -LiteralPath $stopRequest) { Remove-Item -LiteralPath $stopRequest }
    $client = Start-Process -FilePath $binary -ArgumentList @('run','-c', ('"' + $configPath + '"')) `
        -WorkingDirectory $runtime -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $runtime 'client.log') `
        -RedirectStandardError (Join-Path $runtime 'client-error.log')
    $null = $client.Handle
    if (-not $client.HasExited) { $client.Id | Set-Content -LiteralPath $clientPidPath -Encoding ascii }
    $applied = @{
        ssid=$ExpectedSsid; phoneAddress=$PhoneAddress; port=$Port
        interfaceAlias=$InterfaceAlias; resolvedInterface=$effectiveAlias
        ipv6=[bool]$EnableIPv6; dnsPreset=$DnsPreset; customDohUrl=$CustomDohUrl
        mtu=$Mtu; bypassLan=[bool]$BypassLan; blockQuic=[bool]$BlockQuic
    }
    [IO.File]::WriteAllText((Join-Path $runtime 'applied-settings.json'),($applied | ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    Set-ClientState 'ROUTING_READY'
    Write-Output "Routing application TCP and UDP through your phone ($effectiveAlias -> $PhoneAddress`:$Port, DNS=$DnsPreset, MTU=$Mtu). Press Ctrl+C to stop."
    $disconnectStreak = 0
    while (-not $client.HasExited) {
        Start-Sleep -Seconds 2
        if (Test-Path -LiteralPath $stopRequest) { break }
        $linkState = Get-HotspotLinkState
        if ($linkState -eq 'DIFFERENT_SSID') {
            # Immediately disconnect so phone routing never leaks onto campus/other Wi-Fi (e.g. GSBWIFI/eduroam).
            Write-Output 'Wi-Fi switched to another network. Stopping routing immediately.'
            break
        } elseif ($linkState -eq 'DISCONNECTED') {
            $disconnectStreak++
            if ($disconnectStreak -ge 3) {
                Write-Output 'Hotspot disconnected for more than 6 seconds. Stopping routing.'
                break
            }
        } else {
            $disconnectStreak = 0
        }
        $client.Refresh()
    }
    if ($client.HasExited -and $client.ExitCode -ne 0) {
        $engineFailed = $true
        $client.WaitForExit()
        Get-Content -LiteralPath (Join-Path $runtime 'client-error.log') -Tail 20
        throw "Client exited with code $($client.ExitCode)."
    }
} finally {
    if ($client -and -not $client.HasExited) { Stop-Process -Id $client.Id -ErrorAction SilentlyContinue; $client.WaitForExit() }
    if ($client -and (Test-Path -LiteralPath $clientPidPath) -and
        (Get-Content -LiteralPath $clientPidPath -Raw).Trim() -eq "$($client.Id)") {
        Remove-Item -LiteralPath $clientPidPath
    }
    Write-Output 'Phone routing stopped. No adapter DNS or system proxy was rewritten by this script.'
    if ($engineFailed) { Set-ClientState 'FAILED' 'ENGINE_EXIT' } else { Set-ClientState 'STOPPED' }
}
} finally {
    if ($sessionLocked) { $sessionMutex.ReleaseMutex() }
    if ($sessionMutex) { $sessionMutex.Dispose() }
}
