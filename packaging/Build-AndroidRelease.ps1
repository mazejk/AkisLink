param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskWorkspace=Split-Path $PSScriptRoot
if(-not $OutputDirectory){$OutputDirectory=Join-Path $taskWorkspace 'releases/2.0.0-preview.2'}
if(Test-Path -LiteralPath (Join-Path $OutputDirectory 'Source.zip')){throw 'Saved release is frozen. Use a new version/output directory.'}
New-Item -ItemType Directory -Path $OutputDirectory -Force|Out-Null
$signingFolder=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'SplitWire/Signing'
New-Item -ItemType Directory -Path $signingFolder -Force|Out-Null
$store=Join-Path $signingFolder 'splitwire-release.p12'
$secret=Join-Path $signingFolder 'password.dpapi'
$keytool='C:\Program Files\OpenLogic\jdk-21.0.6.7-hotspot\bin\keytool.exe'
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
            & $keytool -genkeypair -keystore $store -storetype PKCS12 -alias splitwire -keyalg RSA -keysize 3072 -sigalg SHA256withRSA -validity 10000 -dname 'CN=SplitWire Release, O=SplitWire' -storepass:env SPLITWIRE_SIGNING_PASSWORD -keypass:env SPLITWIRE_SIGNING_PASSWORD -noprompt *> (Join-Path $taskWorkspace '.tools/release-key-generation.log')
            $keyExit=$LASTEXITCODE
        }finally{$ErrorActionPreference=$previousPreference}
        if($keyExit -ne 0){throw 'Release key creation failed. Preserve signing files and inspect the local log.'}
    }
    $env:JAVA_HOME='C:\Program Files\OpenLogic\jdk-21.0.6.7-hotspot'
    $env:ANDROID_HOME=Join-Path $taskWorkspace '.tools/sdk';$env:GRADLE_USER_HOME=Join-Path $taskWorkspace '.tools/gradle'
    $log=Join-Path $taskWorkspace '.tools/android-release-build.log'
    $previousPreference=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        & (Join-Path $taskWorkspace 'android/gradlew.bat') -p (Join-Path $taskWorkspace 'android') assembleRelease lintRelease --console=plain --no-daemon *> $log
        $buildExit=$LASTEXITCODE
    } finally { $ErrorActionPreference=$previousPreference }
    if($buildExit -ne 0){Get-Content $log -Tail 20;throw 'Release build/lint failed.'}
    $apk=Join-Path $OutputDirectory 'AkisLink-2.0.0-preview.2.apk'
    Copy-Item (Join-Path $taskWorkspace 'android/app/build/outputs/apk/release/app-release.apk') $apk
    & (Join-Path $env:ANDROID_HOME 'build-tools/34.0.0/apksigner.bat') verify --verbose --print-certs $apk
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
