# Builds the Google Play upload for Within Prayer, signed with YOUR upload key, and collects everything Play asks for:
#   artifacts\store\WithinPrayer\GooglePlay\release-code-<N>\WithinPrayer-<N>-Play.aab
#   ...\mapping.txt                 -> Play Console: App bundle explorer > the version > Downloads > ReTrace mapping file
#   ...\native-debug-symbols.zip    -> same page > Native debug symbols (only when the build has libraries with symbols)
#
# Run from the repository root:   .\WithinPrayer\publish-play.ps1   (uses the upload key in .signing\)
#                           or:   .\WithinPrayer\publish-play.ps1 -Keystore D:\keys\withinprayer-upload.jks -Alias upload
# Passwords are asked here and passed to the build as environment variables of this process only (env: syntax),
# so they never appear on a command line or in a file. Raise <ApplicationVersion> in WithinPrayer.csproj for each upload.
param(
    [string]$Keystore = $env:WITHINPRAYER_KEYSTORE,
    [string]$Alias = $env:WITHINPRAYER_KEY_ALIAS,
    [switch]$SkipFrontendBuild
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# The upload key Play knows (CN=Within Prayer Upload, O=Rynex; SHA-256 3F:84:F9:F6...) lives in .signing\ (kept out of
# git): within-prayer-upload.p12 with its password in within-prayer-upload-password.txt, so it works on any PC (copy
# the whole folder). within-prayer-upload.dpapi is the same password encrypted by Windows for one user on one PC
# (ConvertFrom-SecureString), read only when the text file is missing. Used when no keystore is given.
$signing = Join-Path $root ".signing"
$p12 = Join-Path $signing "within-prayer-upload.p12"
$dpapi = Join-Path $signing "within-prayer-upload.dpapi"
$p12Password = Join-Path $signing "within-prayer-upload-password.txt"
if (-not $Keystore -and (Test-Path $p12)) {
    $Keystore = $p12
    if ((Test-Path $p12Password) -and -not $env:WITHINPRAYER_STORE_PASS) {
        $env:WITHINPRAYER_STORE_PASS = (Get-Content $p12Password -Raw).Trim()
        $env:WITHINPRAYER_KEY_PASS = $env:WITHINPRAYER_STORE_PASS
    }
    if ((Test-Path $dpapi) -and -not $env:WITHINPRAYER_STORE_PASS) {
        $secure = (Get-Content $dpapi -Raw).Trim() | ConvertTo-SecureString
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
        try { $env:WITHINPRAYER_STORE_PASS = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
        $env:WITHINPRAYER_KEY_PASS = $env:WITHINPRAYER_STORE_PASS
    }
    if (-not $Alias -and $env:WITHINPRAYER_STORE_PASS) {
        $tool = Get-ChildItem "C:\Program Files\Android\openjdk\*\bin\keytool.exe", "C:\Program Files\Microsoft\jdk*\bin\keytool.exe", "C:\Program Files\Eclipse Foundation\*\bin\keytool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($tool) {
            $line = & $tool.FullName -list -storetype PKCS12 -keystore $p12 -storepass:env WITHINPRAYER_STORE_PASS 2>$null | Select-String "PrivateKeyEntry" | Select-Object -First 1
            if ($line) { $Alias = ($line.ToString() -split ",")[0].Trim() }
        }
    }
}
# A key made by new-upload-key.ps1 (only after Play reset the upload key).
if (-not $Keystore -and (Test-Path (Join-Path $signing "withinprayer-upload.jks"))) {
    $Keystore = Join-Path $signing "withinprayer-upload.jks"
    if (-not $Alias) { $Alias = "upload" }
    $passwordFile = Join-Path $signing "upload-password.txt"
    if ((Test-Path $passwordFile) -and -not $env:WITHINPRAYER_STORE_PASS) {
        $env:WITHINPRAYER_STORE_PASS = (Get-Content $passwordFile -Raw).Trim()
        $env:WITHINPRAYER_KEY_PASS = $env:WITHINPRAYER_STORE_PASS
    }
}

if (-not $Keystore) { $Keystore = Read-Host "Upload keystore file (.jks or .keystore)" }
if (-not (Test-Path $Keystore)) { throw "Keystore not found: $Keystore" }
if (-not $Alias) { $Alias = Read-Host "Key alias" }

function Read-Secret([string]$prompt) {
    $secure = Read-Host $prompt -AsSecureString
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}
if (-not $env:WITHINPRAYER_STORE_PASS) { $env:WITHINPRAYER_STORE_PASS = Read-Secret "Keystore password" }
if (-not $env:WITHINPRAYER_KEY_PASS) {
    $keyPass = Read-Secret "Key password (Enter = same as keystore)"
    $env:WITHINPRAYER_KEY_PASS = if ($keyPass) { $keyPass } else { $env:WITHINPRAYER_STORE_PASS }
}

try {
    $publishArgs = @(
        "publish", (Join-Path $root "WithinPrayer\WithinPrayer.csproj"),
        "-c", "Release", "-f", "net10.0-android",
        "-p:RuntimeIdentifier=android-arm64",
        "-p:AndroidPackageFormat=aab", "-p:AndroidPackageFormats=aab",
        "-p:AndroidKeyStore=true",
        "-p:AndroidSigningKeyStore=$((Resolve-Path $Keystore).Path)",
        "-p:AndroidSigningKeyAlias=$Alias",
        "-p:AndroidSigningStorePass=env:WITHINPRAYER_STORE_PASS",
        "-p:AndroidSigningKeyPass=env:WITHINPRAYER_KEY_PASS"
    )
    if ($SkipFrontendBuild) { $publishArgs += "-p:SkipFrontendBuild=true" }
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
} finally {
    Remove-Item Env:WITHINPRAYER_STORE_PASS, Env:WITHINPRAYER_KEY_PASS -ErrorAction SilentlyContinue
}

& node (Join-Path $root "tools\package-play-release.mjs")
if ($LASTEXITCODE -ne 0) { throw "Packaging failed ($LASTEXITCODE)" }

$keytool = Get-ChildItem "C:\Program Files\Android\openjdk\*\bin\keytool.exe", "C:\Program Files\Microsoft\jdk*\bin\keytool.exe", "C:\Program Files\Eclipse Foundation\*\bin\keytool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
$bundle = Get-ChildItem (Join-Path $root "artifacts\store\WithinPrayer\GooglePlay") -Recurse -Filter "WithinPrayer-*-Play.aab" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($keytool -and $bundle) {
    Write-Host "`nSigned by (must be your Play upload key, not 'Android Debug'):"
    & $keytool.FullName -printcert -jarfile $bundle.FullName | Select-String "Owner:|SHA256:" | Select-Object -First 2
}
