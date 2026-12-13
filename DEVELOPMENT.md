# Audio Resume development

## Build and test

Install the .NET 10 SDK. The project chooses its target framework from the exact `JellyfinVersion` NuGet version. The release builds use 10.11.0 with .NET 9 and 12.0.0 with .NET 10. For a local compilation against a different server patch, use an exact version such as `-p:JellyfinVersion=12.4.0`.

```sh
dotnet restore tests/AudioResume.Tests/AudioResume.Tests.csproj -p:JellyfinVersion=12.0.0
dotnet test tests/AudioResume.Tests/AudioResume.Tests.csproj --no-restore -c Release -p:JellyfinVersion=12.0.0
python3 -m unittest discover -s tests -p 'test_*.py'
```

`build.ps1` and `build.sh` build into `dist/<JellyfinVersion>`. Both default to 12.0.0.

## Catalog

CI compiles and tests both release targets, builds two ZIPs, and validates the proposed catalog. The ZIP root contains the license and the plugin DLL with the dashboard page embedded. Jellyfin provides the referenced server assemblies and writes the installed plugin metadata from the catalog.

To publish, increment `VersionPrefix` in the project, then dispatch the **Audio Resume** workflow on `main` with **Publish** enabled and release notes. The workflow verifies the uploaded ZIPs before making the release public, then pushes the merged manifest to `main`. The workflow token needs permission to push the catalog update. A branch rule that blocks the push will leave the release available on GitHub and the catalog update pending.

Jellyfin filters on a minimum `targetAbi` and sorts compatible packages by their plugin version. The same source release therefore assigns revision `.0` to 10.11 and `.1` to 12. Jellyfin identifies an installed version by plugin version, so each ZIP has a distinct assembly and catalog version.

## Live verification

Use the library picker to select a Music library and enable logging at Debug for `Jellyfin.Plugin.AudioResume` if you need to see when a seek is requested.

1. Play a track longer than the minimum, stop at a recognizable position, and replay. Check the actual player position after its first progress report.
2. Repeat after a server restart and on a different client signed into the same account. Verify another account starts independently.
3. Verify an unselected library and a short track start from their usual positions. Finish a tracked track and replay it from the beginning.
4. Try two devices playing the same track. The newest playback owns writes for that user and item. Verify that stopping the older one does not replace the newer checkpoint.
5. Repeat with Jellyfin Enhanced enabled on the clients where you use it.

Positions live in `AudioResume/positions.json` under Jellyfin’s plugin configurations directory. An unsupported or unconfirmed seek leaves the checkpoint available until playback reaches it. The plugin makes one seek request per playback. A client that exits without reporting a stop can lose progress since its last saved report.
