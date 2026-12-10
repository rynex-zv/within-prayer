@echo off
setlocal

if "%WITHINPRAYER_KEYSTORE%"=="" (
  echo WITHINPRAYER_KEYSTORE is not set.
  exit /b 1
)

if "%WITHINPRAYER_KEY_ALIAS%"=="" (
  echo WITHINPRAYER_KEY_ALIAS is not set.
  exit /b 1
)

if "%WITHINPRAYER_STORE_PASS%"=="" (
  echo WITHINPRAYER_STORE_PASS is not set.
  exit /b 1
)

if "%WITHINPRAYER_KEY_PASS%"=="" (
  echo WITHINPRAYER_KEY_PASS is not set.
  exit /b 1
)

dotnet publish "%~dp0WithinPrayer.csproj" ^
  -c Release ^
  -f net10.0-android ^
  -p:RuntimeIdentifier=android-arm64 ^
  -p:AndroidPackageFormat=aab ^
  -p:AndroidKeyStore=true ^
  -p:AndroidSigningKeyStore="%WITHINPRAYER_KEYSTORE%" ^
  -p:AndroidSigningKeyAlias="%WITHINPRAYER_KEY_ALIAS%" ^
  -p:AndroidSigningStorePass="%WITHINPRAYER_STORE_PASS%" ^
  -p:AndroidSigningKeyPass="%WITHINPRAYER_KEY_PASS%"
