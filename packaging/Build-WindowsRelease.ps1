param(
    [string]$OutputDirectory,
    [string]$Version
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskWorkspace=Split-Path $PSScriptRoot
$meta=Get-Content -LiteralPath (Join-Path $taskWorkspace 'version.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if(-not $Version){$Version=[string]$meta.version}
$assemblyVersion=[string]$meta.assemblyVersion
$channel=[string]$meta.channel
$singBoxVersion=[string]$meta.singBoxVersion
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskWorkspace ('releases/'+$Version)}
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'Source.zip')){throw 'Saved release is frozen. Use a new version/output directory.'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
$stage=Join-Path $taskWorkspace ('.tools/package-'+$Version+'-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $stage 'windows/bin'),(Join-Path $stage 'windows/assets'),(Join-Path $stage 'licenses') -Force|Out-Null
foreach($file in @('SplitWire.ps1','ClientWorker.ps1','Connect-Hotspot.ps1','Stop-Hotspot.ps1','SessionState.ps1','Runtime.ps1','ClientIdentity.cs')){
    Copy-Item (Join-Path $taskWorkspace ('windows/'+$file)) (Join-Path $stage ('windows/'+$file))
}
foreach($asset in @('akislink.png','akislink.ico')){Copy-Item (Join-Path $taskWorkspace ('windows/assets/'+$asset)) (Join-Path $stage 'windows/assets')}
Copy-Item (Join-Path $taskWorkspace 'windows/bin/sing-box.exe') (Join-Path $stage 'windows/bin/sing-box.exe')
$singBoxLicense=Join-Path $taskWorkspace ("windows/bin/sing-box-$singBoxVersion-windows-amd64/LICENSE")
if(-not(Test-Path -LiteralPath $singBoxLicense)){
    $foundLicense=Get-ChildItem -Path (Join-Path $taskWorkspace 'windows/bin') -Recurse -Filter 'LICENSE' -ErrorAction SilentlyContinue | Select-Object -First 1
    if($foundLicense){$singBoxLicense=$foundLicense.FullName}
}
Copy-Item $singBoxLicense (Join-Path $stage 'licenses/sing-box-GPL-3.0.txt')
$rootLicense=Join-Path $taskWorkspace 'LICENSE'
if(-not(Test-Path -LiteralPath $rootLicense)){$rootLicense=Join-Path $taskWorkspace 'android/LICENSE'}
Copy-Item $rootLicense (Join-Path $stage 'licenses/AkisLink-GPL-3.0.txt')
Copy-Item (Join-Path $taskWorkspace 'packaging/THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $taskWorkspace 'packaging/RELEASE-README.md') (Join-Path $stage 'README.md')
[IO.File]::WriteAllText((Join-Path $stage 'windows/release.json'),(@{version=$Version;channel=$channel;runtime='LocalAppData/AkisLink/Runtime';engine="sing-box $singBoxVersion"}|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
$hashes=[ordered]@{}
Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative=$_.FullName.Substring($stage.Length+1).Replace('\','/')
    $hashes[$relative]=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
[IO.File]::WriteAllText((Join-Path $stage 'manifest.json'),(@{version=$Version;files=$hashes}|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
$payload=Join-Path $taskWorkspace ('.tools/payload-'+[Guid]::NewGuid().ToString('N')+'.zip')
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$payload,[IO.Compression.CompressionLevel]::Optimal,$false)
$versionCs=Join-Path $taskWorkspace ('.tools/VersionInfo-'+[Guid]::NewGuid().ToString('N')+'.cs')
$escapedVersion=$Version.Replace('\','\\').Replace('"','\"')
$versionSource=@"
using System.Reflection;
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$escapedVersion")]
internal static class BuildVersion {
    public const string Version = "$escapedVersion";
}
"@
[IO.File]::WriteAllText($versionCs,$versionSource,[Text.UTF8Encoding]::new($false))
$csc=Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$framework=Split-Path $csc
$exe=Join-Path $OutputDirectory ('AkisLink-'+$Version+'-windows-x64.exe')
$arguments=@('/nologo','/target:winexe','/platform:x64','/optimize+',('/out:'+$exe),('/win32icon:'+(Join-Path $taskWorkspace 'assets/akislink.ico')),('/resource:'+$payload+',AkisLink.Payload'),'/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll',('/reference:'+(Join-Path $framework 'System.IO.Compression.dll')),('/reference:'+(Join-Path $framework 'System.IO.Compression.FileSystem.dll')),(Join-Path $taskWorkspace 'packaging/SplitWireLauncher.cs'),$versionCs)
try {
    & $csc @arguments
    if($LASTEXITCODE -ne 0){throw 'Windows EXE compilation failed.'}
} finally {
    Remove-Item -LiteralPath $versionCs -ErrorAction SilentlyContinue
}
Copy-Item (Join-Path $stage 'manifest.json') (Join-Path $OutputDirectory 'windows-payload-manifest.json')
Write-Output ('Windows standalone launcher compiled: '+$exe)
