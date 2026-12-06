param([switch]$SkipTests, [switch]$SkipAndroid)
$ErrorActionPreference='Stop'
$taskWorkspace=Split-Path $PSScriptRoot

if(-not $SkipAndroid){
    if(-not $env:JAVA_HOME -or -not(Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin/javac.exe'))){
        $javac=Get-Command javac.exe -ErrorAction SilentlyContinue
        if($javac){$env:JAVA_HOME=Split-Path (Split-Path $javac.Source)}
        elseif(Test-Path -LiteralPath 'C:\Program Files\OpenLogic\jdk-21.0.6.7-hotspot'){$env:JAVA_HOME='C:\Program Files\OpenLogic\jdk-21.0.6.7-hotspot'}
    }
    if(-not $env:ANDROID_HOME){
        foreach($candidate in @($env:ANDROID_SDK_ROOT, (Join-Path $taskWorkspace '.tools/sdk'), (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Android/Sdk'))){
            if($candidate -and (Test-Path -LiteralPath $candidate)){$env:ANDROID_HOME=$candidate; break}
        }
    }
    if(-not $env:GRADLE_USER_HOME){$env:GRADLE_USER_HOME=Join-Path $taskWorkspace '.tools/gradle'}
    $gradle=Join-Path $taskWorkspace 'android/gradlew.bat'
    $project=Join-Path $taskWorkspace 'android'
    & $gradle -p $project assembleDebug lintDebug --console=plain --no-daemon
    if($LASTEXITCODE -ne 0){throw 'Android assembly/lint failed.'}
    if(-not $SkipTests){
        # Java's Windows @argument-file launcher uses the native code page. Gradle
        # must write its test-worker classpath file with the matching encoding.
        $encoding=[Text.Encoding]::Default.WebName
        if($PSVersionTable.PSVersion.Major -ge 7){$encoding=[Globalization.CultureInfo]::CurrentCulture.TextInfo.ANSICodePage}
        & $gradle -p $project testDebugUnitTest ("-Dorg.gradle.jvmargs=-Xmx2048m -Dfile.encoding="+$encoding) --console=plain --no-daemon
        if($LASTEXITCODE -ne 0){throw 'Android unit tests failed.'}
    }
    New-Item -ItemType Directory -Path (Join-Path $taskWorkspace 'artifacts') -Force | Out-Null
    Copy-Item (Join-Path $project 'app/build/outputs/apk/debug/app-debug.apk') (Join-Path $taskWorkspace 'artifacts/AkisLink-debug.apk')
}
& powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File (Join-Path $taskWorkspace 'windows/SplitWire.ps1') -SmokeTest
if($LASTEXITCODE -ne 0){throw 'Desktop interface verification failed.'}
Write-Output 'Assembly, lint and requested interface/unit checks passed. Device/network checks are separate.'
