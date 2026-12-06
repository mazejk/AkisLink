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
    return '2.0.0-preview.2-dev'
}
