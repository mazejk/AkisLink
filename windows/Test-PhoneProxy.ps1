[CmdletBinding()]
param(
    [string]$PhoneAddress = '127.0.0.1',
    [ValidateRange(1,65535)][int]$Port = 1088,
    [ValidateSet('Direct','Split','Disorder')][string]$Profile = 'Direct',
    [string[]]$Urls = @('https://www.cloudflare.com/cdn-cgi/trace', 'https://discord.com', 'https://www.roblox.com')
)
$ErrorActionPreference = 'Stop'
$curl = (Get-Command curl.exe -ErrorAction Stop).Source
$ready = $false
$deadline = [DateTime]::UtcNow.AddSeconds(15)
while (-not $ready -and [DateTime]::UtcNow -lt $deadline) {
    $probe = [Net.Sockets.TcpClient]::new()
    try {
        $connect = $probe.ConnectAsync($PhoneAddress, $Port)
        if ($connect.Wait(500) -and $probe.Connected) {
            $stream = $probe.GetStream()
            $stream.ReadTimeout = 500
            $stream.Write([byte[]]@(5,1,0), 0, 3)
            $ready = ($stream.ReadByte() -eq 5 -and $stream.ReadByte() -eq 0)
        }
    } catch { } finally { $probe.Dispose() }
    if (-not $ready) { Start-Sleep -Milliseconds 200 }
}
if (-not $ready) { throw 'Phone SOCKS5 proxy did not become ready. Check the app and ADB forwarding.' }
foreach ($url in $Urls) {
    $parsed = [uri]$url
    if ($parsed.Scheme -ne 'https') { throw 'Tests require HTTPS URLs.' }
    # Remote DNS through SOCKS; no Windows DNS/proxy configuration changes.
    & $curl --silent --show-error --output NUL --max-time 20 `
        --socks5-hostname "${PhoneAddress}:$Port" `
        --write-out "$Profile $($parsed.Host): HTTP=%{http_code} connect=%{time_connect}s TLS=%{time_appconnect}s total=%{time_total}s speed=%{speed_download}B/s`n" $url
    if ($LASTEXITCODE -ne 0) { Write-Warning "Proxy test failed for $($parsed.Host), curl exit $LASTEXITCODE" }
}
