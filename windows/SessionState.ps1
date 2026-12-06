function Set-ClientState([string]$Phase,[string]$Code='') {
    . (Join-Path $PSScriptRoot 'Runtime.ps1')
    $stateDirectory = Get-SplitWireRuntime
    New-Item -ItemType Directory -Path $stateDirectory -Force | Out-Null
    $destination = Join-Path $stateDirectory 'session-state.json'
    $temporary = Join-Path $stateDirectory ("session-$PID.tmp")
    $data = @{phase=$Phase;code=$Code;timestamp=[DateTime]::UtcNow.ToString('o')}
    [IO.File]::WriteAllText($temporary,($data | ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $temporary -Destination $destination -Force
}
