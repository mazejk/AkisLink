param(
    [string]$Version,
    [string]$VendorSourcePath
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$taskWorkspace=Split-Path $PSScriptRoot
$meta=Get-Content -LiteralPath (Join-Path $taskWorkspace 'version.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if(-not $Version){$Version=[string]$meta.version}
$singBoxVersion=[string]$meta.singBoxVersion
$singBoxRevision=[string]$meta.singBoxRevision
$release=Join-Path $taskWorkspace ('releases/'+$Version)
foreach($name in @("AkisLink-$Version.apk","AkisLink-$Version-windows-x64.exe",'android-signer.pem','windows-payload-manifest.json')){if(-not(Test-Path -LiteralPath (Join-Path $release $name))){throw ('Required release file missing: '+$name)}}
$sourceArchive=Join-Path $release 'Source.zip'
if(Test-Path -LiteralPath $sourceArchive){throw 'Snapshot already exists. Use a new version rather than overwrite a saved release.'}
Copy-Item (Join-Path $PSScriptRoot 'RELEASE-README.md') (Join-Path $release 'README.md')
Copy-Item (Join-Path $PSScriptRoot 'RELEASE-NOTES.md') $release
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.md') $release
$vendorName="sing-box-$singBoxVersion-source.zip"
$vendorSource=$VendorSourcePath
if(-not $vendorSource){
    $searchRoots=@((Join-Path $taskWorkspace 'releases'), (Join-Path $taskWorkspace '.tools'))
    foreach($root in $searchRoots){
        if(Test-Path -LiteralPath $root){
            $found=Get-ChildItem -LiteralPath $root -Recurse -Filter $vendorName -ErrorAction SilentlyContinue | Select-Object -First 1
            if($found){$vendorSource=$found.FullName; break}
        }
    }
}
if(-not $vendorSource -or -not(Test-Path -LiteralPath $vendorSource)){throw "Matching sing-box source archive ($vendorName) required. Pass -VendorSourcePath."}
if([IO.Path]::GetFullPath($vendorSource) -ne [IO.Path]::GetFullPath((Join-Path $release $vendorName))){
    Copy-Item $vendorSource (Join-Path $release $vendorName)
}
$sourceFiles=[Collections.Generic.List[string]]::new()
$queue=[Collections.Generic.Queue[string]]::new()
foreach($folder in @('android','windows','tools','assets','packaging')){$queue.Enqueue((Join-Path $taskWorkspace $folder))}
while($queue.Count){
    $directory=$queue.Dequeue()
    foreach($item in Get-ChildItem -LiteralPath $directory -Force){
        if($item.PSIsContainer){
            if($item.Name -in @('.git','.gradle','.cxx','.idea','build','runtime','bin')){continue}
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw ('Unexpected source link: '+$item.Name)}
            $queue.Enqueue($item.FullName)
        }else{
            if($item.Name -in @('.git','local.properties') -or $item.Extension -in @('.p12','.jks','.keystore','.dpapi')){continue}
            $sourceFiles.Add($item.FullName)
        }
    }
}
foreach($file in Get-ChildItem -LiteralPath $taskWorkspace -File){if($file.Extension -eq '.cmd' -or $file.Name -in @('README.md','.gitignore','version.json','LICENSE','BUILDING.md','RELEASE-NOTES.md','THIRD-PARTY-NOTICES.md','VERIFICATION.md')){$sourceFiles.Add($file.FullName)}}
$stream=[IO.File]::Open($sourceArchive,[IO.FileMode]::CreateNew)
$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$false)
try{
    foreach($file in $sourceFiles){$relative=$file.Substring($taskWorkspace.Length+1).Replace('\','/');[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,$relative,[IO.Compression.CompressionLevel]::Optimal)|Out-Null}
}finally{$zip.Dispose();$stream.Dispose()}
$certPem=Get-Content -LiteralPath (Join-Path $release 'android-signer.pem') -Raw -Encoding ASCII
$certBase64=($certPem -replace '-----BEGIN CERTIFICATE-----','' -replace '-----END CERTIFICATE-----','' -replace '\s','')
$certBytes=[Convert]::FromBase64String($certBase64)
$sha=[Security.Cryptography.SHA256]::Create()
$signerSha=([BitConverter]::ToString($sha.ComputeHash($certBytes))).Replace('-','').ToLowerInvariant()
$sha.Dispose()
$metadata=@{name='AkisLink';version=$Version;createdUtc=[DateTime]::UtcNow.ToString('o');channel=[string]$meta.channel;android=@{package='app.akislink.hotspot.release';versionCode=[int]$meta.versionCode;abi='arm64-v8a';minimumSdk=29;signerSha256=$signerSha};windows=@{architecture='x64';gui='WPF / Windows PowerShell 5.1';engine="sing-box $singBoxVersion";engineRevision=$singBoxRevision;authenticodeSigned=$false};defaultPreset='Default (DPI bypass off)';sourceFileCount=$sourceFiles.Count;unverified=@('latest release on phone','carrier accounting','sustained stability','games and voice','GSBWIFI and eduroam','general IPv6')}
[IO.File]::WriteAllText((Join-Path $release 'release.json'),($metadata|ConvertTo-Json -Depth 6),[Text.UTF8Encoding]::new($false))
$hashLines=Get-ChildItem -LiteralPath $release -File|Sort-Object Name|ForEach-Object{(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$_.Name}
[IO.File]::WriteAllLines((Join-Path $release 'SHA256SUMS.txt'),[string[]]$hashLines,[Text.UTF8Encoding]::new($false))
$bundle=Join-Path $release ("AkisLink-$Version.zip")
$stream=[IO.File]::Open($bundle,[IO.FileMode]::CreateNew);$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$false)
try{foreach($file in Get-ChildItem -LiteralPath $release -File){if($file.FullName -eq $bundle){continue};[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$file.Name,[IO.Compression.CompressionLevel]::Optimal)|Out-Null}}finally{$zip.Dispose();$stream.Dispose()}
[IO.File]::WriteAllText(($bundle+'.sha256'),((Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($bundle)+[Environment]::NewLine),[Text.UTF8Encoding]::new($false))
Write-Output ("Saved $Version with $($sourceFiles.Count) source files and binary/source checksums.")
