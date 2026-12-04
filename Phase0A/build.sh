#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
output="$(realpath -m "${1:-dist}")"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT

harmony_url=https://github.com/pardeike/HarmonyRimWorld/releases/download/v3.0.4.0/HarmonyMod.zip
curl --fail --silent --show-error --location --retry 3 "$harmony_url" -o "$scratch/HarmonyMod.zip"
printf '%s  %s\n' 11915764d4546c487a897b014aff5669feaaa2dcb5d7ea917c46fc2a38d30d69 "$scratch/HarmonyMod.zip" |
    sha256sum --check
unzip -p "$scratch/HarmonyMod.zip" HarmonyMod/1.7/Assemblies/0Harmony.dll > "$scratch/0Harmony.dll"

revision="$(git rev-parse HEAD)"
dotnet build Phase0A/Source/Rimfolk.Phase0A.csproj --configuration Release \
    "-p:RimfolkHarmonyPath=$scratch/0Harmony.dll" "-p:SourceRevisionId=$revision"
dotnet run --file Phase0A/Validation/CheckPatches.cs -- \
    "${NUGET_PACKAGES:-$HOME/.nuget/packages}/krafs.rimworld.ref/1.7.5028/ref/net10.0" \
    "$scratch/0Harmony.dll" "$PWD/Phase0A/Assemblies/Rimfolk.Phase0A.dll" "$revision"

mod="$scratch/RimfolkPhase0A"
mkdir -p "$mod/About" "$mod/Assemblies" "$output"
cp Phase0A/About/About.xml "$mod/About/"
cp Phase0A/Assemblies/Rimfolk.Phase0A.dll "$mod/Assemblies/"
cp Phase0A/README.md "$mod/README.md"
printf 'Version: 0.1.0\nCommit: %s\nGame references: RimWorld 1.7.5028\nHarmony mod: 3.0.4.0\n' "$revision" > "$mod/BUILD.txt"

archive="Rimfolk-Phase0A-v0.1.0-${revision:0:12}.zip"
(cd "$scratch" && zip -q -r "$archive" RimfolkPhase0A)
python3 Phase0A/Validation/check_zip.py "$scratch/$archive" "$revision"
cp "$scratch/$archive" "$output/"
sha256sum "$output/$archive"
