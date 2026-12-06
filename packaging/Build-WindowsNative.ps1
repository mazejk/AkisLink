param(
    [string]$OutputDirectory,
    [string]$Version,
    [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$taskWorkspace = Split-Path $PSScriptRoot
$meta = Get-Content -LiteralPath (Join-Path $taskWorkspace 'version.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $Version) { $Version = [string]$meta.version }
$singBoxVersion = [string]$meta.singBoxVersion
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskWorkspace ("releases/$Version") }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

$stage = Join-Path $taskWorkspace (".tools/native-stage-$Version-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $stage 'bin'), (Join-Path $stage 'licenses') -Force | Out-Null

$scArg = if ($SelfContained) { 'true' } else { 'false' }
& dotnet publish (Join-Path $taskWorkspace 'windows-app/AkisLink.Desktop/AkisLink.Desktop.csproj') `
    -c Release -r win-x64 --self-contained $scArg -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'AkisLink.Desktop publish failed.' }

& dotnet publish (Join-Path $taskWorkspace 'windows-app/AkisLink.Service/AkisLink.Service.csproj') `
    -c Release -r win-x64 --self-contained $scArg -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'AkisLink.Service publish failed.' }

$singBoxExe = Join-Path $taskWorkspace 'windows/bin/sing-box.exe'
if (Test-Path -LiteralPath $singBoxExe) {
    Copy-Item $singBoxExe (Join-Path $stage 'bin/sing-box.exe') -Force
    $sbLic = Join-Path $taskWorkspace "windows/bin/sing-box-$singBoxVersion-windows-amd64/LICENSE"
    if (Test-Path -LiteralPath $sbLic) { Copy-Item $sbLic (Join-Path $stage 'licenses/sing-box-GPL-3.0.txt') -Force }
}
Copy-Item (Join-Path $taskWorkspace 'LICENSE') (Join-Path $stage 'licenses/AkisLink-GPL-3.0.txt') -Force
Copy-Item (Join-Path $taskWorkspace 'THIRD-PARTY-NOTICES.md') $stage -Force
Copy-Item (Join-Path $taskWorkspace 'README.md') $stage -Force

$zipPath = Join-Path $OutputDirectory ("AkisLink-$Version-windows-native-x64.zip")
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath, [IO.Compression.CompressionLevel]::Optimal, $false)
Write-Output ("Native Windows bundle built: $zipPath")
