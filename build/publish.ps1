<#
.SYNOPSIS
    Builds the portable Paper AI: a self-contained folder packed into an archive.

.DESCRIPTION
    Publishes the application for one runtime without trimming (trimming breaks plugin loading), adds the bundled
    Telegram plugin, templates, documentation and licences, and packs everything with a single PaperAi folder inside:

      win-x64, win-arm64          the desktop application (PaperAi.App)  -> artifacts/PaperAi-<version>-<runtime>.zip
      linux-*, osx-*              the web mode (PaperAi.Web)              -> artifacts/PaperAi-<version>-<runtime>.tar.gz

    Linux and macOS archives are tar.gz because zip does not keep the executable permission of the program. The data
    folder is not part of the archive, so a new version can be unpacked over an old one.

    Optional default Telegram keys: set PAPERAI_TELEGRAM_API_ID and PAPERAI_TELEGRAM_API_HASH before running. They end
    up readable inside the plugin, so only use keys you are prepared to publish.

.EXAMPLE
    pwsh build/publish.ps1
    pwsh build/publish.ps1 -Runtime linux-x64
#>
[CmdletBinding()]
param(
    [ValidateSet("win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64")]
    [string] $Runtime = "win-x64",
    [string] $Output = "artifacts"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$props = [xml](Get-Content -Raw (Join-Path $root "Directory.Build.props"))
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw "No <Version> in Directory.Build.props" }

$desktop = $Runtime.StartsWith("win-")
$project = if ($desktop) { "src/PaperAi.App/PaperAi.App.csproj" } else { "src/PaperAi.Web/PaperAi.Web.csproj" }
$executable = if ($desktop) { "PaperAi.exe" } else { "PaperAi" }
$extension = if ($desktop) { ".zip" } else { ".tar.gz" }

$name = "PaperAi-$version-$Runtime"
$outputDir = Join-Path $root $Output
$stagingRoot = Join-Path $outputDir $name
$app = Join-Path $stagingRoot "PaperAi"
$archive = Join-Path $outputDir "$name$extension"

if (Test-Path $stagingRoot) { Remove-Item -Recurse -Force $stagingRoot }
if (Test-Path $archive) { Remove-Item -Force $archive }
if (Test-Path "$archive.sha256") { Remove-Item -Force "$archive.sha256" }

$keys = if ($env:PAPERAI_TELEGRAM_API_ID -and $env:PAPERAI_TELEGRAM_API_HASH) { "yes" } else { "no" }
Write-Host "Publishing Paper AI $version for $Runtime from $project (default Telegram keys: $keys)"
# The Windows application can be built on Linux and macOS too (CI), with the Windows targeting packs.
$windowsTargeting = if ($desktop -and -not $IsWindows) { "-p:EnableWindowsTargeting=true" } else { "-p:EnableWindowsTargeting=false" }

dotnet publish (Join-Path $root $project) `
    --configuration Release `
    --runtime $Runtime `
    --self-contained true `
    --output $app `
    -p:PublishTrimmed=false `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=embedded `
    -p:PublishDocumentationFiles=false `
    -p:PublishReferencesDocumentationFiles=false `
    $windowsTargeting
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

foreach ($file in "README.md", "README.ru.md", "COPYING", "COPYING.LESSER", "THIRD-PARTY-NOTICES.md") {
    Copy-Item (Join-Path $root $file) $app
}

# What a portable copy must contain to start and to load the bundled plugin.
$required = @($executable, "plugins/Telegram/PaperAi.Sources.Telegram.dll", "plugins/Telegram/plugin.json",
    "templates/newspaper/template.html", "templates/digest/template.html", "docs/telegram-keys.ru.md", "docs/user-guide.en.md")
if (-not $desktop) { $required += "wwwroot/_framework" }
foreach ($path in $required) {
    if (-not (Test-Path (Join-Path $app $path))) { throw "Missing in the published folder: $path" }
}
foreach ($unwanted in "data", "plugins/Telegram/PaperAi.Plugin.Abstractions.dll") {
    if (Test-Path (Join-Path $app $unwanted)) { throw "Must not be in the published folder: $unwanted" }
}

if ($desktop) {
    Compress-Archive -Path $app -DestinationPath $archive -CompressionLevel Optimal
}
else {
    # Entries carry Unix permissions: the program and native libraries are executable, everything else is not.
    $executableMode = [System.IO.UnixFileMode]"UserRead, UserWrite, UserExecute, GroupRead, GroupExecute, OtherRead, OtherExecute"
    $fileMode = [System.IO.UnixFileMode]"UserRead, UserWrite, GroupRead, OtherRead"
    $stream = [System.IO.File]::Create($archive)
    try {
        $gzip = [System.IO.Compression.GZipStream]::new($stream, [System.IO.Compression.CompressionLevel]::Optimal)
        $tar = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Pax, $false)
        try {
            $items = @(Get-Item $app) + @(Get-ChildItem -Recurse -Force $app | Sort-Object FullName)
            foreach ($item in $items) {
                $relative = [System.IO.Path]::GetRelativePath($stagingRoot, $item.FullName).Replace('\', '/')
                if ($item.PSIsContainer) {
                    $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::Directory, "$relative/")
                    $entry.Mode = $executableMode
                    $entry.ModificationTime = $item.LastWriteTimeUtc
                    $tar.WriteEntry($entry)
                    continue
                }

                $isExecutable = $relative -eq "PaperAi/$executable" -or $relative -eq "PaperAi/createdump" -or $item.Name -match '\.(so|dylib)$'
                $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $relative)
                $entry.Mode = if ($isExecutable) { $executableMode } else { $fileMode }
                $entry.ModificationTime = $item.LastWriteTimeUtc
                $data = [System.IO.File]::OpenRead($item.FullName)
                try {
                    $entry.DataStream = $data
                    $tar.WriteEntry($entry)
                }
                finally {
                    $data.Dispose()
                }
            }
        }
        finally {
            $tar.Dispose()
            $gzip.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

$size = [math]::Round((Get-Item $archive).Length / 1MB, 1)
# The checksum goes into the release notes, so that users can check the download.
$hash = (Get-FileHash -Algorithm SHA256 $archive).Hash.ToLowerInvariant()
Set-Content -Path "$archive.sha256" -Value "$hash  $name$extension" -Encoding ascii -NoNewline
Write-Host "Done: $archive ($size MB)"
Write-Host "SHA-256: $hash"
