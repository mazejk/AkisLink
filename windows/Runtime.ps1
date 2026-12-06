function Get-SplitWireRuntime {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'release.json')) {
        return Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'AkisLink\Runtime'
    }
    return Join-Path $PSScriptRoot 'runtime'
}
function Get-SplitWireVersion {
    $manifest = Join-Path $PSScriptRoot 'release.json'
    if (Test-Path -LiteralPath $manifest) {
        return (Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).version
    }
    $rootVersion = Join-Path (Split-Path $PSScriptRoot) 'version.json'
    if (Test-Path -LiteralPath $rootVersion) {
        return ((Get-Content -LiteralPath $rootVersion -Raw -Encoding UTF8 | ConvertFrom-Json).version + '-dev')
    }
    return '2.0.0-dev'
}
function Resolve-AdbExecutable([string]$CustomPath = '') {
    if (-not [string]::IsNullOrWhiteSpace($CustomPath) -and (Test-Path -LiteralPath $CustomPath)) {
        return $CustomPath
    }
    $cmd = Get-Command adb.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $repoRoot = Split-Path $PSScriptRoot
    $candidates = @(
        (Join-Path $PSScriptRoot 'bin\adb.exe'),
        (Join-Path $PSScriptRoot 'bin\platform-tools\adb.exe'),
        (Join-Path $repoRoot '.tools\sdk\platform-tools\adb.exe'),
        (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Android\Sdk\platform-tools\adb.exe')
    )
    if ($env:ANDROID_HOME) { $candidates += (Join-Path $env:ANDROID_HOME 'platform-tools\adb.exe') }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) { return $candidate }
    }
    return $null
}
function Get-AkisLinkSavedSettings {
    $runtime = Get-SplitWireRuntime
    $settingsPath = Join-Path $runtime 'user-settings.json'
    $defaults = [ordered]@{
        connectionMode = 'wifi'
        adbPath = ''
        ssid = 'DIRECT-AL-AkisLink'
        phoneAddress = '192.168.49.1'
        port = 1080
        interfaceAlias = 'Auto'
        ipv6 = $false
        dnsPreset = 'cloudflare'
        customDohUrl = ''
        mtu = 1400
        bypassLan = $true
        blockQuic = $false
        dataSaver = $true
        bypassApps = ''
    }
    if (Test-Path -LiteralPath $settingsPath) {
        try {
            $saved = Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($key in @($defaults.Keys)) {
                if ($null -ne $saved.$key) { $defaults[$key] = $saved.$key }
            }
        } catch { }
    }
    return $defaults
}
