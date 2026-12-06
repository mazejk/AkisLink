[CmdletBinding()]
param(
    [string]$ApkPath = '',
    [string]$PhoneAddress = '192.168.49.1',
    [int]$Port = 1080,
    [int]$UdpSamples = 5,
    [switch]$UseAdbTcpTest,
    [string]$ReportPath = ''
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot
$reportLines = [Collections.Generic.List[string]]::new()
function Add-Report([string]$Line) {
    Write-Output $Line
    $reportLines.Add($Line)
}

Add-Report "# AkisLink Hardware Verification Run — $([DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm:ss')) UTC"
Add-Report ""

# 1. ADB device check
$adb = Get-Command adb.exe -ErrorAction SilentlyContinue
if ($adb) {
    $devices = @(& $adb.Source devices | Select-Object -Skip 1 | Where-Object { $_ -match '\sdevice$' })
    if ($devices.Count -gt 0) {
        Add-Report "- **ADB device**: Connected ($($devices.Count) device)"
        if ($ApkPath) {
            if (-not (Test-Path -LiteralPath $ApkPath)) { throw "APK not found: $ApkPath" }
            & $adb.Source install -r $ApkPath | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'APK installation failed.' }
            Add-Report "- **APK install**: PASS ($([IO.Path]::GetFileName($ApkPath)))"
        }
        $pkgCheck = & $adb.Source shell pm list packages app.akislink.hotspot 2>$null
        Add-Report "- **Installed packages**: $(($pkgCheck -join ', ').Trim())"

        if ($UseAdbTcpTest) {
            & $adb.Source forward tcp:1088 tcp:$Port | Out-Null
            Add-Report "- **ADB TCP forward**: localhost:1088 -> phone:$Port"
            try {
                $proxyOut = & (Join-Path $repoRoot 'windows\Test-PhoneProxy.ps1') -PhoneAddress '127.0.0.1' -Port 1088 -Profile 'Direct' 2>&1
                foreach ($line in $proxyOut) { Add-Report "  - $line" }
            } finally {
                & $adb.Source forward --remove tcp:1088 2>$null | Out-Null
            }
        }
    } else {
        Add-Report "- **ADB device**: Not connected (skipping ADB install/forward)"
    }
} else {
    Add-Report "- **ADB**: Not on PATH (skipping ADB checks)"
}

# 2. Phone SOCKS5 reachability check (Wi-Fi Direct path)
if (-not $UseAdbTcpTest) {
    $socksReachable = $false
    $probe = [Net.Sockets.TcpClient]::new()
    try {
        $conn = $probe.ConnectAsync($PhoneAddress, $Port)
        if ($conn.Wait(3000) -and $probe.Connected) {
            $stream = $probe.GetStream()
            $stream.ReadTimeout = 3000
            $stream.Write([byte[]]@(5,1,0), 0, 3)
            $socksReachable = ($stream.ReadByte() -eq 5 -and $stream.ReadByte() -eq 0)
        }
    } catch { } finally { $probe.Dispose() }
    Add-Report "- **Phone SOCKS5 ($PhoneAddress`:$Port)**: $(if($socksReachable){'PASS'}else{'UNREACHABLE'})"

    if ($socksReachable) {
        $httpsOut = & (Join-Path $repoRoot 'windows\Test-PhoneProxy.ps1') -PhoneAddress $PhoneAddress -Port $Port -Profile 'Direct' 2>&1
        Add-Report "- **HTTPS over phone SOCKS5**:"
        foreach ($line in $httpsOut) { Add-Report "  - $line" }
    }
}

# 3. Ordinary Windows UDP / STUN multi-sample latency & loss probe
$latencies = [Collections.Generic.List[double]]::new()
$failures = 0
for ($i = 1; $i -le $UdpSamples; $i++) {
    try {
        $out = & (Join-Path $repoRoot 'windows\Test-Udp.ps1') 2>&1 | Out-String
        if ($out -match '([\d.,]+)\s*ms') {
            $val = [double]::Parse($Matches[1].Replace(',', '.'), [Globalization.CultureInfo]::InvariantCulture)
            $latencies.Add($val)
        } else {
            $failures++
        }
    } catch {
        $failures++
    }
    Start-Sleep -Milliseconds 300
}
if ($latencies.Count -gt 0) {
    $avg = ($latencies | Measure-Object -Average).Average
    $min = ($latencies | Measure-Object -Minimum).Minimum
    $max = ($latencies | Measure-Object -Maximum).Maximum
    Add-Report ("- **Windows UDP/STUN ($UdpSamples samples)**: $($latencies.Count)/$UdpSamples passed • min={0:N1} ms, avg={1:N1} ms, max={2:N1} ms, loss=$failures" -f $min, $avg, $max)
} else {
    Add-Report "- **Windows UDP/STUN ($UdpSamples samples)**: 0/$UdpSamples passed (routing may not be active)"
}

if ($ReportPath) {
    [IO.File]::WriteAllLines($ReportPath, [string[]]$reportLines, [Text.UTF8Encoding]::new($false))
    Write-Output "Saved verification report to $ReportPath"
}
