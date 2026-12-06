param(
    [string]$OutputDirectory,
    [string]$Version
)
$ErrorActionPreference='Stop'
$taskWorkspace=Split-Path $PSScriptRoot
$meta=Get-Content -LiteralPath (Join-Path $taskWorkspace 'version.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if(-not $Version){$Version=[string]$meta.version}
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskWorkspace ('releases/'+$Version)}
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'Source.zip')){throw 'Saved release is frozen. Use a new version/output directory.'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
New-Item -ItemType Directory -Path (Join-Path $taskWorkspace '.tools') -Force|Out-Null

function Resolve-JdkHome {
    if($env:JAVA_HOME -and (Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin/keytool.exe'))){return $env:JAVA_HOME}
    $javac=Get-Command javac.exe -ErrorAction SilentlyContinue
    if($javac){
        $candidate=Split-Path (Split-Path $javac.Source)
        if(Test-Path -LiteralPath (Join-Path $candidate 'bin/keytool.exe')){return $candidate}
    }
    foreach($root in @('C:\Program Files\OpenLogic','C:\Program Files\Eclipse Adoptium','C:\Program Files\Microsoft','C:\Program Files\Java')){
        if(Test-Path -LiteralPath $root){
            $found=Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'bin/keytool.exe') } | Select-Object -First 1
            if($found){return $found.FullName}
        }
    }
    throw 'JDK 21 not found. Set JAVA_HOME to a JDK installation.'
}

function Resolve-AndroidHome {
    foreach($candidate in @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, (Join-Path $taskWorkspace '.tools/sdk'), (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Android/Sdk'))){
        if($candidate -and (Test-Path -LiteralPath $candidate)){return $candidate}
    }
    throw 'Android SDK not found. Set ANDROID_HOME or install into .tools/sdk.'
}

$javaHome=Resolve-JdkHome
$androidHome=Resolve-AndroidHome
$keytool=Join-Path $javaHome 'bin/keytool.exe'

$signingFolder=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'SplitWire/Signing'
New-Item -ItemType Directory -Path $signingFolder -Force|Out-Null
$store=Join-Path $signingFolder 'splitwire-release.p12'
$secret=Join-Path $signingFolder 'password.dpapi'
if((Test-Path -LiteralPath $store) -ne (Test-Path -LiteralPath $secret)){throw 'Signing key/password pair incomplete. Preserve and recover existing credentials before building.'}
if(-not(Test-Path -LiteralPath $secret)){
    $bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create();$rng.GetBytes($bytes);$rng.Dispose()
    $password=([BitConverter]::ToString($bytes)).Replace('-','')
    $protected=ConvertTo-SecureString $password -AsPlainText -Force | ConvertFrom-SecureString
    [IO.File]::WriteAllText($secret,$protected)
}else{
    $secure=Get-Content -LiteralPath $secret -Raw | ConvertTo-SecureString
    $credential=[Management.Automation.PSCredential]::new('splitwire',$secure);$password=$credential.GetNetworkCredential().Password
}
$env:SPLITWIRE_SIGNING_STORE=$store;$env:SPLITWIRE_SIGNING_PASSWORD=$password
try {
    if(-not(Test-Path -LiteralPath $store)){
        $previousPreference=$ErrorActionPreference
        try {
            $ErrorActionPreference='Continue'
            & $keytool -genkeypair -keystore $store -storetype PKCS12 -alias splitwire -keyalg RSA -keysize 3072 -sigalg SHA256withRSA -validity 10000 -dname 'CN=AkisLink Release, O=AkisLink' -storepass:env SPLITWIRE_SIGNING_PASSWORD -keypass:env SPLITWIRE_SIGNING_PASSWORD -noprompt *> (Join-Path $taskWorkspace '.tools/release-key-generation.log')
            $keyExit=$LASTEXITCODE
        }finally{$ErrorActionPreference=$previousPreference}
        if($keyExit -ne 0){throw 'Release key creation failed. Preserve signing files and inspect the local log.'}
    }
    $env:JAVA_HOME=$javaHome
    $env:ANDROID_HOME=$androidHome
    if(-not $env:GRADLE_USER_HOME){$env:GRADLE_USER_HOME=Join-Path $taskWorkspace '.tools/gradle'}
    $log=Join-Path $taskWorkspace '.tools/android-release-build.log'
    $previousPreference=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        & (Join-Path $taskWorkspace 'android/gradlew.bat') -p (Join-Path $taskWorkspace 'android') assembleRelease lintRelease --console=plain --no-daemon *> $log
        $buildExit=$LASTEXITCODE
    } finally { $ErrorActionPreference=$previousPreference }
    if($buildExit -ne 0){Get-Content $log -Tail 20;throw 'Release build/lint failed.'}
    $apk=Join-Path $OutputDirectory ("AkisLink-$Version.apk")
    Copy-Item (Join-Path $taskWorkspace 'android/app/build/outputs/apk/release/app-release.apk') $apk
    $apksigner=Join-Path $env:ANDROID_HOME 'build-tools/34.0.0/apksigner.bat'
    if(-not(Test-Path -LiteralPath $apksigner)){
        $foundSigner=Get-ChildItem -Path (Join-Path $env:ANDROID_HOME 'build-tools') -Recurse -Filter 'apksigner.bat' -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
        if($foundSigner){$apksigner=$foundSigner.FullName}
    }
    & $apksigner verify --verbose --print-certs $apk
    if($LASTEXITCODE -ne 0){throw 'APK signature verification failed.'}
    $previousPreference=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        & $keytool -exportcert -rfc -keystore $store -alias splitwire -storepass:env SPLITWIRE_SIGNING_PASSWORD -file (Join-Path $OutputDirectory 'android-signer.pem') *> (Join-Path $taskWorkspace '.tools/release-cert-export.log')
        $exportExit=$LASTEXITCODE
    }finally{$ErrorActionPreference=$previousPreference}
    if($exportExit -ne 0){throw 'Public certificate export failed.'}
    Get-Content $log -Tail 8
    Write-Output ('Release signing key retained outside the workspace: '+$signingFolder)
}finally{
    Remove-Item Env:SPLITWIRE_SIGNING_PASSWORD -ErrorAction SilentlyContinue
    Remove-Item Env:SPLITWIRE_SIGNING_STORE -ErrorAction SilentlyContinue
    $password=$null;$credential=$null;$secure=$null
}
