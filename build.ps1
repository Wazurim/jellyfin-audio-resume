param(
    [string]$JellyfinVersion = '12.0.0'
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Jellyfin.Plugin.AudioResume.csproj'
$output = Join-Path $PSScriptRoot "dist/$JellyfinVersion"
dotnet build $project --configuration Release "-p:JellyfinVersion=$JellyfinVersion" --output $output
exit $LASTEXITCODE
