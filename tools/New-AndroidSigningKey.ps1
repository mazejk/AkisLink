param(
    [string]$OutFile = (Join-Path (Split-Path $PSScriptRoot) 'akislink-release.p12'),
    [string]$Alias = 'akislink',
    [string]$Password
)
$ErrorActionPreference = 'Stop'
if (-not $Password) {
    $sec = Read-Host -AsSecureString 'Enter a strong keystore password (save it for GitHub Secret AKISLINK_SIGNING_PASSWORD)'
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { $Password = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}
if ([string]::IsNullOrWhiteSpace($Password) -or $Password.Length -lt 6) {
    throw 'Keystore password must be at least 6 characters.'
}
$keytool = Get-Command keytool -ErrorAction SilentlyContinue
if (-not $keytool) {
    throw 'keytool (JDK) was not found in PATH. Install JDK 21 or add JAVA_HOME\bin to PATH.'
}
& $keytool.Source -genkeypair -v -storetype PKCS12 -keystore $OutFile -alias $Alias `
    -keyalg RSA -keysize 4096 -validity 10000 -storepass $Password -keypass $Password `
    -dname 'CN=AkisLink, OU=mazejk, O=AkisLink, C=TR'
if ($LASTEXITCODE -ne 0) { throw 'keytool failed.' }

$b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($OutFile))
$b64Path = "$OutFile.base64.txt"
Set-Content -LiteralPath $b64Path -Value $b64 -NoNewline -Encoding ASCII
Write-Output "Created keystore: $OutFile (gitignored — NEVER commit this file!)"
Write-Output "Base64 saved to:  $b64Path"
Write-Output ''
Write-Output 'Add these 3 GitHub Repository Secrets (Settings -> Secrets and variables -> Actions):'
Write-Output '  1. AKISLINK_SIGNING_STORE_BASE64  = contents of the .base64.txt file'
Write-Output '  2. AKISLINK_SIGNING_PASSWORD      = the password you entered'
Write-Output "  3. AKISLINK_SIGNING_ALIAS         = $Alias"
Write-Output 'Then delete the .base64.txt file and back up the .p12 file safely offline.'
