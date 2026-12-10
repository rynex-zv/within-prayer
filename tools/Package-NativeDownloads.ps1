param(
    [Parameter(Mandatory = $true)]
    [string]$WebVersion,

    [Parameter(Mandatory = $true)]
    [string]$WindowsSource
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "WithinPrayer\WithinPrayer.csproj"
[xml]$projectXml = Get-Content -LiteralPath $project
$appVersion = ([string]($projectXml.Project.PropertyGroup | Where-Object { -not $_.Condition -and $_.ApplicationDisplayVersion } | Select-Object -First 1).ApplicationDisplayVersion).Trim()  # the unconditional one; the Store (MSIX) group has its own
if ([string]::IsNullOrWhiteSpace($appVersion)) { throw "ApplicationDisplayVersion is missing." }

$downloads = Join-Path $root "Pray.web\src\public\downloads"
$androidName = "WithinPrayer-Android-$appVersion-web$WebVersion.apk"
$windowsName = "WithinPrayer-Windows-x64-$appVersion-web$WebVersion.zip"
$androidSource = Join-Path $root "WithinPrayer\bin\Release\net10.0-android\publish\com.rynex.withinprayer-Signed.apk"
$windowsSource = Join-Path $root $WindowsSource
$androidTarget = Join-Path $downloads "android\$androidName"
$windowsTarget = Join-Path $downloads "windows\$windowsName"

if (-not (Test-Path -LiteralPath $androidSource)) { throw "Android Release APK is missing: $androidSource" }
if (-not (Test-Path -LiteralPath $windowsSource)) { throw "Windows Release directory is missing: $windowsSource" }
if (-not (Test-Path -LiteralPath (Join-Path $windowsSource "WithinPrayer.exe"))) { throw "Windows Release executable is missing." }
$windowsVersion = (Get-Item -LiteralPath (Join-Path $windowsSource "WithinPrayer.dll")).VersionInfo.ProductVersion.Split('+')[0]
if ($windowsVersion -ne $appVersion) { throw "Windows Release version $windowsVersion does not match $appVersion." }
$embeddedVersion = (Get-Content -Raw -LiteralPath (Join-Path $windowsSource "web\version.web.json")) | ConvertFrom-Json
if ([string]$embeddedVersion.build -ne $WebVersion) { throw "Windows embedded web version does not match $WebVersion." }
New-Item -ItemType Directory -Force -Path (Split-Path $androidTarget), (Split-Path $windowsTarget) | Out-Null

Copy-Item -LiteralPath $androidSource -Destination $androidTarget -Force
# A smoke run creates a WebView2 profile beside the executable. It contains runtime
# state and can remain locked; it must never be shipped with the application.
$windowsFiles = @(Get-ChildItem -LiteralPath $windowsSource | Where-Object { $_.Name -notlike '*.WebView2' } | ForEach-Object FullName)
Compress-Archive -LiteralPath $windowsFiles -DestinationPath $windowsTarget -CompressionLevel Optimal -Force -ErrorAction Stop
if (-not $?) { throw "Windows archive creation failed." }

$manifest = @{
    files = @(
        @{ platform = "android"; kind = "apk"; url = "/downloads/android/$androidName"; label = "Download Android APK"; version = "$appVersion (web $WebVersion)" },
        @{ platform = "windows"; kind = "zip"; url = "/downloads/windows/$windowsName"; label = "Download Windows x64 ZIP"; version = "$appVersion (web $WebVersion)" }
    )
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $downloads "manifest.json") -Encoding utf8

Write-Output $androidTarget
Write-Output $windowsTarget
