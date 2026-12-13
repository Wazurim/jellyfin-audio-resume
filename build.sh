#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
version="${1:-12.0.0}"
dotnet build Jellyfin.Plugin.AudioResume.csproj --configuration Release "-p:JellyfinVersion=$version" --output "dist/$version"
