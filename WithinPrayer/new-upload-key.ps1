# ONLY when the upload key is lost: .signing\within-prayer-upload.p12 is the key Play knows.
# Makes a new Google Play upload key for Within Prayer in .signing\ (kept out of git), with a password YOU choose.
#   .signing\withinprayer-upload.jks     the key              -> back this up outside the project too
#   .signing\upload-password.txt         its password         -> back this up too (password manager)
#   .signing\upload_certificate.pem      the public part      -> Play Console: App integrity > App signing >
#                                                                 Request upload key reset (attach this file)
# Run from the repository root:   .\WithinPrayer\new-upload-key.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root ".signing"
$keystore = Join-Path $dir "withinprayer-upload.jks"
$passwordFile = Join-Path $dir "upload-password.txt"
$certificate = Join-Path $dir "upload_certificate.pem"
New-Item -ItemType Directory -Force $dir | Out-Null
if (Test-Path $keystore) { throw "A key already exists: $keystore (move it away first; it may be the one Play knows)" }

$keytool = Get-ChildItem "C:\Program Files\Android\openjdk\*\bin\keytool.exe", "C:\Program Files\Microsoft\jdk*\bin\keytool.exe", "C:\Program Files\Eclipse Foundation\*\bin\keytool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $keytool) { throw "keytool.exe not found (install a JDK)" }

function Read-Secret([string]$prompt) {
    $secure = Read-Host $prompt -AsSecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}
$password = Read-Secret "New password for the upload key (at least 6 characters)"
if ($password.Length -lt 6) { throw "Too short: keytool needs at least 6 characters" }
if ($password -ne (Read-Secret "The same password again")) { throw "The passwords differ" }

$env:WITHINPRAYER_NEW_PASS = $password
try {
    & $keytool.FullName -genkeypair -keystore $keystore -storetype JKS -alias upload -keyalg RSA -keysize 2048 -validity 10000 `
        -dname "CN=Within Prayer Upload, O=Rynex" -storepass:env WITHINPRAYER_NEW_PASS -keypass:env WITHINPRAYER_NEW_PASS
    if ($LASTEXITCODE -ne 0) { throw "keytool failed ($LASTEXITCODE)" }
    & $keytool.FullName -exportcert -rfc -keystore $keystore -alias upload -file $certificate -storepass:env WITHINPRAYER_NEW_PASS
    if ($LASTEXITCODE -ne 0) { throw "Exporting the certificate failed ($LASTEXITCODE)" }
} finally {
    Remove-Item Env:WITHINPRAYER_NEW_PASS -ErrorAction SilentlyContinue
}
Set-Content -Path $passwordFile -Value $password -NoNewline -Encoding utf8
Write-Host "`nNew upload key: $keystore"
Write-Host "Password saved: $passwordFile"
Write-Host "For Play:       $certificate"
& $keytool.FullName -printcert -file $certificate | Select-String "Owner:|SHA256:"
