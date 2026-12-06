#!/bin/sh
# Builds the portable Paper AI web mode on Linux or macOS without PowerShell: the same archive as
# `pwsh build/publish.ps1 -Runtime <runtime>` for the linux-* and osx-* runtimes.
#
# The application is published as a self-contained folder without trimming (trimming breaks plugin loading), with the
# bundled Telegram plugin, templates, documentation and licences, and packed into
# artifacts/PaperAi-<version>-<runtime>.tar.gz with a single PaperAi folder inside, plus a .sha256 file. The data folder
# is not part of the archive, so a new version can be unpacked over an old one.
#
# Optional default Telegram keys: set PAPERAI_TELEGRAM_API_ID and PAPERAI_TELEGRAM_API_HASH before running. They end up
# readable inside the plugin, so only use keys you are prepared to publish.
#
# Usage: build/publish.sh [--runtime linux-x64|linux-arm64|osx-x64|osx-arm64] [--output <folder>]
# The runtime defaults to the one of this machine; the output folder to artifacts. Windows archives: build/publish.ps1.

set -eu

usage() {
    sed -n 's/^# \(Usage: .*\)/\1/p' "$0"
}

fail() {
    echo "publish.sh: $*" >&2
    exit 1
}

root=$(cd "$(dirname "$0")/.." && pwd)
runtime=
output=artifacts

while [ $# -gt 0 ]; do
    case $1 in
        --runtime) [ $# -ge 2 ] || fail "--runtime needs a value"; runtime=$2; shift 2 ;;
        --output) [ $# -ge 2 ] || fail "--output needs a value"; output=$2; shift 2 ;;
        -h | --help) usage; exit 0 ;;
        *) usage >&2; exit 2 ;;
    esac
done

if [ -z "$runtime" ]; then
    case "$(uname -s) $(uname -m)" in
        "Linux x86_64") runtime=linux-x64 ;;
        "Linux aarch64" | "Linux arm64") runtime=linux-arm64 ;;
        "Darwin x86_64") runtime=osx-x64 ;;
        "Darwin arm64") runtime=osx-arm64 ;;
        *) fail "no default runtime for $(uname -s) $(uname -m); pass --runtime" ;;
    esac
fi
case $runtime in
    linux-x64 | linux-arm64 | osx-x64 | osx-arm64) ;;
    *) fail "unsupported runtime $runtime: use linux-x64, linux-arm64, osx-x64 or osx-arm64" ;;
esac

version=$(sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -n 1)
[ -n "$version" ] || fail "no <Version> in Directory.Build.props"

case $output in
    /*) output_dir=$output ;;
    *) output_dir=$root/$output ;;
esac
name=PaperAi-$version-$runtime
staging_root=$output_dir/$name
app=$staging_root/PaperAi
archive=$output_dir/$name.tar.gz

mkdir -p "$output_dir"
rm -rf -- "${staging_root:?}"
rm -f -- "${archive:?}" "${archive:?}.sha256"

if [ -n "${PAPERAI_TELEGRAM_API_ID:-}" ] && [ -n "${PAPERAI_TELEGRAM_API_HASH:-}" ]; then keys=yes; else keys=no; fi
echo "Publishing Paper AI $version for $runtime from src/PaperAi.Web/PaperAi.Web.csproj (default Telegram keys: $keys)"

dotnet publish "$root/src/PaperAi.Web/PaperAi.Web.csproj" \
    --configuration Release \
    --runtime "$runtime" \
    --self-contained true \
    --output "$app" \
    -p:PublishTrimmed=false \
    -p:PublishSingleFile=false \
    -p:PublishReadyToRun=true \
    -p:DebugType=embedded \
    -p:PublishDocumentationFiles=false \
    -p:PublishReferencesDocumentationFiles=false \
    -p:EnableWindowsTargeting=false ||
    fail "dotnet publish failed"

for file in README.md README.ru.md COPYING COPYING.LESSER THIRD-PARTY-NOTICES.md; do
    cp "$root/$file" "$app/"
done

# What a portable copy must contain to start and to load the bundled plugin.
for path in PaperAi plugins/Telegram/PaperAi.Sources.Telegram.dll plugins/Telegram/plugin.json \
    templates/newspaper/template.html templates/digest/template.html docs/telegram-keys.ru.md docs/user-guide.en.md \
    wwwroot/_framework; do
    [ -e "$app/$path" ] || fail "missing in the published folder: $path"
done
for path in data plugins/Telegram/PaperAi.Plugin.Abstractions.dll; do
    [ ! -e "$app/$path" ] || fail "must not be in the published folder: $path"
done

# The program and native libraries are executable, everything else is not.
find "$app" -type d -exec chmod 755 {} +
find "$app" -type f -exec chmod 644 {} +
find "$app" -type f \( -name '*.so' -o -name '*.dylib' \) -exec chmod 755 {} +
chmod 755 "$app/PaperAi"
if [ -f "$app/createdump" ]; then chmod 755 "$app/createdump"; fi

# COPYFILE_DISABLE keeps the macOS tar from adding ._ files with extended attributes.
COPYFILE_DISABLE=1 tar -czf "$archive" -C "$staging_root" PaperAi

# The checksum goes into the release notes, so that users can check the download.
if command -v sha256sum > /dev/null 2>&1; then
    hash=$(sha256sum "$archive" | cut -d ' ' -f 1)
else
    hash=$(shasum -a 256 "$archive" | cut -d ' ' -f 1)
fi
printf '%s  %s' "$hash" "$name.tar.gz" > "$archive.sha256"
size=$(wc -c < "$archive" | awk '{ printf "%.1f", $1 / 1048576 }')
echo "Done: $archive ($size MB)"
echo "SHA-256: $hash"
