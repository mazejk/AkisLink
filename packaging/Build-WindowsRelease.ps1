param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskWorkspace=Split-Path $PSScriptRoot
$version='2.0.0-preview.2'
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskWorkspace ('releases/'+$version)}
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'Source.zip')){throw 'Saved release is frozen. Use a new version/output directory.'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
$stage=Join-Path $taskWorkspace ('.tools/package-'+$version+'-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $stage 'windows/bin'),(Join-Path $stage 'windows/assets'),(Join-Path $stage 'licenses') -Force|Out-Null
foreach($file in @('SplitWire.ps1','ClientWorker.ps1','Connect-Hotspot.ps1','Stop-Hotspot.ps1','SessionState.ps1','Runtime.ps1','ClientIdentity.cs')){
    Copy-Item (Join-Path $taskWorkspace ('windows/'+$file)) (Join-Path $stage ('windows/'+$file))
}
foreach($asset in @('akislink.png','akislink.ico')){Copy-Item (Join-Path $taskWorkspace ('windows/assets/'+$asset)) (Join-Path $stage 'windows/assets')}
Copy-Item (Join-Path $taskWorkspace 'windows/bin/sing-box.exe') (Join-Path $stage 'windows/bin/sing-box.exe')
Copy-Item (Join-Path $taskWorkspace 'windows/bin/sing-box-1.14.2-windows-amd64/LICENSE') (Join-Path $stage 'licenses/sing-box-GPL-3.0.txt')
Copy-Item (Join-Path $taskWorkspace 'android/LICENSE') (Join-Path $stage 'licenses/AkisLink-GPL-3.0.txt')
Copy-Item (Join-Path $taskWorkspace 'packaging/THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $taskWorkspace 'packaging/RELEASE-README.md') (Join-Path $stage 'README.md')
[IO.File]::WriteAllText((Join-Path $stage 'windows/release.json'),(@{version=$version;channel='preview';runtime='LocalAppData/AkisLink/Runtime';engine='sing-box 1.14.2'}|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
$hashes=[ordered]@{}
Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative=$_.FullName.Substring($stage.Length+1).Replace('\','/')
    $hashes[$relative]=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
[IO.File]::WriteAllText((Join-Path $stage 'manifest.json'),(@{version=$version;files=$hashes}|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
$payload=Join-Path $taskWorkspace ('.tools/payload-'+[Guid]::NewGuid().ToString('N')+'.zip')
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$payload,[IO.Compression.CompressionLevel]::Optimal,$false)
$csc=Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$framework=Split-Path $csc
$exe=Join-Path $OutputDirectory ('AkisLink-'+$version+'-windows-x64.exe')
$arguments=@('/nologo','/target:winexe','/platform:x64','/optimize+',('/out:'+$exe),('/win32icon:'+(Join-Path $taskWorkspace 'assets/akislink.ico')),('/resource:'+$payload+',AkisLink.Payload'),'/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll',('/reference:'+(Join-Path $framework 'System.IO.Compression.dll')),('/reference:'+(Join-Path $framework 'System.IO.Compression.FileSystem.dll')),(Join-Path $taskWorkspace 'packaging/SplitWireLauncher.cs'))
& $csc @arguments
if($LASTEXITCODE -ne 0){throw 'Windows EXE compilation failed.'}
Copy-Item (Join-Path $stage 'manifest.json') (Join-Path $OutputDirectory 'windows-payload-manifest.json')
Write-Output ('Windows standalone launcher compiled: '+$exe)
