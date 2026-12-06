[CmdletBinding()]
param(
    [string]$PhoneAddress = '192.168.49.1',
    [ValidateRange(1,65535)][int]$Port = 1080,
    [string]$InterfaceAlias = 'Wi-Fi',
    [string]$ExpectedSsid = 'DIRECT-AL-AkisLink',
    [switch]$EnableIPv6,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SessionState.ps1')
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
. (Join-Path $PSScriptRoot 'Runtime.ps1')
$runtime = Get-SplitWireRuntime
$parsedAddress = $null
if (-not [Net.IPAddress]::TryParse($PhoneAddress, [ref]$parsedAddress) -or
    $parsedAddress.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) {
    throw 'PhoneAddress must be the IPv4 address displayed by the Android app.'
}
if (-not (Test-Path -LiteralPath $binary)) { throw 'Missing windows/bin/sing-box.exe.' }
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
$configPath = Join-Path $runtime 'hotspot.json'
$stopRequest = Join-Path $runtime 'stop-request'
$clientPidPath = Join-Path $runtime 'client.pid'
$config = [ordered]@{
    log = @{ level = 'warn'; timestamp = $true }
    dns = @{
        servers = @(@{
            type='https'; tag='mobile-dns'; server='1.1.1.1'; server_port=443
            path='/dns-query'; tls=@{ enabled=$true; server_name='cloudflare-dns.com' }
            detour='phone'
        })
        final = 'mobile-dns'
        strategy = $(if ($EnableIPv6) { 'prefer_ipv4' } else { 'ipv4_only' })
    }
    inbounds = @(@{
        type='tun'; tag='pc'; interface_name='AkisLinkHotspot'
        address=@('172.28.239.1/30', 'fdfe:dcba:9876::1/126')
        mtu=1500; auto_route=$true; strict_route=$true; stack='mixed'
        route_exclude_address=@("$PhoneAddress/32")
    })
    outbounds = @(@{
        type='socks'; tag='phone'; server=$PhoneAddress; server_port=$Port
        version='5'; bind_interface=$InterfaceAlias
    })
    route = @{
        rules=@(@{action='sniff'}, @{protocol='dns'; action='hijack-dns'})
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
function Test-HotspotConnection {
    $adapter = Get-NetAdapter -Name $InterfaceAlias -ErrorAction SilentlyContinue
    if (-not $adapter -or $adapter.Status -ne 'Up') { return $false }
    # Do not carry phone routing onto GSBWIFI, eduroam, or a different network.
    $wlan = & netsh wlan show interfaces
    return [bool]($wlan | Select-String ('^\s*SSID\s*:\s*' + [regex]::Escape($ExpectedSsid) + '\s*$'))
}
if (-not (Test-HotspotConnection)) { throw "Connect Wi-Fi to $ExpectedSsid first." }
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
    $applied = @{ssid=$ExpectedSsid;phoneAddress=$PhoneAddress;port=$Port;interfaceAlias=$InterfaceAlias;ipv6=[bool]$EnableIPv6}
    [IO.File]::WriteAllText((Join-Path $runtime 'applied-settings.json'),($applied | ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    Set-ClientState 'ROUTING_READY'
    Write-Output 'Routing application TCP and UDP through your phone. Press Ctrl+C to stop.'
    while (-not $client.HasExited) {
        Start-Sleep -Seconds 2
        if (Test-Path -LiteralPath $stopRequest) { break }
        if (-not (Test-HotspotConnection)) { Write-Output 'Hotspot disconnected or Wi-Fi changed. Stopping routing.'; break }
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
