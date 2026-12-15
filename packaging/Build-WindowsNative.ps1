param(
    [string]$OutputDirectory,
    [string]$Version,
    [switch]$SelfContained,
    [switch]$BuildInstaller,
    [switch]$RequireSingBox
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$taskWorkspace = Split-Path $PSScriptRoot
$metaPath = Join-Path $taskWorkspace 'version.json'
$meta = Get-Content -LiteralPath $metaPath -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $Version) { $Version = [string]$meta.version }
$assemblyVersion = if ($meta.assemblyVersion) { [string]$meta.assemblyVersion } else { '3.0.0.0' }
$singBoxVersion = [string]$meta.singBoxVersion
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskWorkspace ("releases/$Version") }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
# Resolve to an absolute path so ZipFile and Inno Setup never write to divergent relative folders.
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).Path

if ($BuildInstaller) { $RequireSingBox = $true }

$stage = Join-Path $taskWorkspace (".tools/native-stage-$Version-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $stage 'bin'), (Join-Path $stage 'licenses') -Force | Out-Null

try {
    $scArg = if ($SelfContained) { 'true' } else { 'false' }
    $verProps = @("-p:Version=$Version", "-p:AssemblyVersion=$assemblyVersion", "-p:FileVersion=$assemblyVersion")

    & dotnet publish (Join-Path $taskWorkspace 'windows-app/AkisLink.Desktop/AkisLink.Desktop.csproj') `
        -c Release -r win-x64 --self-contained $scArg -o $stage --nologo @verProps
    if ($LASTEXITCODE -ne 0) { throw 'AkisLink.Desktop publish failed.' }

    & dotnet publish (Join-Path $taskWorkspace 'windows-app/AkisLink.Service/AkisLink.Service.csproj') `
        -c Release -r win-x64 --self-contained $scArg -o $stage --nologo @verProps
    if ($LASTEXITCODE -ne 0) { throw 'AkisLink.Service publish failed.' }

    # Ensure staged version.json always matches the requested -Version so in-app UpdateChecker never loops.
    if ($Version -ne [string]$meta.version) {
        $meta.version = $Version
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [IO.File]::WriteAllText((Join-Path $stage 'version.json'), ($meta | ConvertTo-Json -Depth 4), $utf8NoBom)
    }

    $singBoxExe = Join-Path $taskWorkspace 'windows/bin/sing-box.exe'
    if (Test-Path -LiteralPath $singBoxExe) {
        Copy-Item $singBoxExe (Join-Path $stage 'bin/sing-box.exe') -Force
        $sbLic = Join-Path $taskWorkspace "windows/bin/sing-box-$singBoxVersion-windows-amd64/LICENSE"
        if (Test-Path -LiteralPath $sbLic) { Copy-Item $sbLic (Join-Path $stage 'licenses/sing-box-GPL-3.0.txt') -Force }
    } elseif ($RequireSingBox) {
        throw "Required sing-box binary not found at $singBoxExe."
    }

    Copy-Item (Join-Path $taskWorkspace 'LICENSE') (Join-Path $stage 'licenses/FCarriers-GPL-3.0.txt') -Force
    Copy-Item (Join-Path $taskWorkspace 'THIRD-PARTY-NOTICES.md') $stage -Force
    Copy-Item (Join-Path $taskWorkspace 'README.md') $stage -Force

    $zipName = if ($SelfContained) { "FCarriers-$Version-windows-portable-x64.zip" } else { "FCarriers-$Version-windows-native-x64.zip" }
    $zipPath = Join-Path $OutputDirectory $zipName
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
    Write-Output ("Native Windows bundle built: $zipPath")

    if ($BuildInstaller) {
        $iscc = @('iscc.exe', 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe', 'C:\Program Files\Inno Setup 6\ISCC.exe') |
            ForEach-Object { $c = Get-Command $_ -ErrorAction SilentlyContinue; if ($c) { $c.Source } elseif (Test-Path -LiteralPath $_) { $_ } } |
            Select-Object -First 1
        if (-not $iscc) {
            throw 'Inno Setup 6 (ISCC.exe) was not found. Install Inno Setup 6 or omit -BuildInstaller.'
        }
        $issPath = Join-Path $PSScriptRoot 'AkisLink.iss'
        & $iscc "/DAppVersion=$Version" "/DSourceDir=$stage" "/DOutputDir=$OutputDirectory" $issPath
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compiler failed.' }
        Write-Output ("Native Windows installer built in: $OutputDirectory")
    }
} finally {
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
