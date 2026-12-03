<#
.SYNOPSIS
    Builds the portable Paper AI: a self-contained folder packed into a zip.

.DESCRIPTION
    Publishes the application for one Windows runtime without trimming (trimming breaks plugin loading), adds the
    bundled Telegram plugin, templates, documentation and licences, and packs everything into
    artifacts\PaperAi-<version>-<runtime>.zip with a single PaperAi folder inside. The data folder is not part of the
    archive, so a new version can be unpacked over an old one.

    Optional default Telegram keys: set PAPERAI_TELEGRAM_API_ID and PAPERAI_TELEGRAM_API_HASH before running. They end
    up readable inside the plugin, so only use keys you are prepared to publish.

.EXAMPLE
    pwsh build/publish.ps1
    pwsh build/publish.ps1 -Runtime win-arm64
#>
[CmdletBinding()]
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string] $Runtime = "win-x64",
    [string] $Output = "artifacts"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$props = [xml](Get-Content -Raw (Join-Path $root "Directory.Build.props"))
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw "No <Version> in Directory.Build.props" }

$name = "PaperAi-$version-$Runtime"
$outputDir = Join-Path $root $Output
$stagingRoot = Join-Path $outputDir $name
$app = Join-Path $stagingRoot "PaperAi"
$zip = Join-Path $outputDir "$name.zip"

if (Test-Path $stagingRoot) { Remove-Item -Recurse -Force $stagingRoot }
if (Test-Path $zip) { Remove-Item -Force $zip }
if (Test-Path "$zip.sha256") { Remove-Item -Force "$zip.sha256" }

$keys = if ($env:PAPERAI_TELEGRAM_API_ID -and $env:PAPERAI_TELEGRAM_API_HASH) { "yes" } else { "no" }
Write-Host "Publishing Paper AI $version for $Runtime (default Telegram keys: $keys)"

dotnet publish (Join-Path $root "src\PaperAi.App\PaperAi.App.csproj") `
    --configuration Release `
    --runtime $Runtime `
    --self-contained true `
    --output $app `
    -p:PublishTrimmed=false `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=embedded `
    -p:PublishDocumentationFiles=false `
    -p:PublishReferencesDocumentationFiles=false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

foreach ($file in "README.md", "README.ru.md", "COPYING", "COPYING.LESSER", "THIRD-PARTY-NOTICES.md") {
    Copy-Item (Join-Path $root $file) $app
}

# What a portable copy must contain to start and to load the bundled plugin.
foreach ($required in "PaperAi.exe", "plugins\Telegram\PaperAi.Sources.Telegram.dll", "plugins\Telegram\plugin.json",
    "templates\newspaper\template.html", "templates\digest\template.html", "docs\telegram-keys.ru.md") {
    if (-not (Test-Path (Join-Path $app $required))) { throw "Missing in the published folder: $required" }
}
foreach ($unwanted in "data", "plugins\Telegram\PaperAi.Plugin.Abstractions.dll") {
    if (Test-Path (Join-Path $app $unwanted)) { throw "Must not be in the published folder: $unwanted" }
}

Compress-Archive -Path $app -DestinationPath $zip -CompressionLevel Optimal
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
# The checksum goes into the release notes, so that users can check the download.
$hash = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Value "$hash  $name.zip" -Encoding ascii -NoNewline
Write-Host "Done: $zip ($size MB)"
Write-Host "SHA-256: $hash"
