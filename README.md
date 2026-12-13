# Audio Resume

**Press play. Pick up where you left off.**

Audio Resume is a Jellyfin plugin for keeping your place in audiobooks, podcasts, and other long audio tracks in Music libraries. It stores listening progress on your server and leaves your library, artwork, and audio files intact.

![Jellyfin plugin](https://img.shields.io/badge/Jellyfin-plugin-00A4DC?style=flat-square&logo=jellyfin&logoColor=white)
![Build](https://github.com/Wazurim/jellyfin-audio-resume/actions/workflows/ci.yml/badge.svg)
![Experimental](https://img.shields.io/badge/status-experimental-EAA522?style=flat-square)

## Features

- Automatic checkpoints and resume for eligible tracks.
- Separate progress for each Jellyfin user, stored across server restarts.
- Cross-device resume when the client reports playback and accepts Jellyfin seek commands.
- A library picker to keep tracking focused on your long-form audio.

## Installation

1. In **Dashboard → Plugins → Repositories**, add a repository named **Audio Resume**.
2. Paste this manifest URL into the repository URL field.

   ```text
   https://raw.githubusercontent.com/Wazurim/jellyfin-audio-resume/main/manifest.json
   ```

3. Once a compatible release appears in **Catalog**, install **Audio Resume** and restart Jellyfin.

The same catalog installation applies to Docker and TrueNAS.

## Configuration

Open **Dashboard → Plugins → Audio Resume**.

| Setting | Default |
| --- | --- |
| Enabled | On |
| Target library | Audiobooks |
| Minimum duration | 15 minutes |
| Save interval | 30 seconds |
| Save on playback stop | On |
| Automatic resume | On |
| Per-user tracking | On |

If your library has a different name, select it in the library picker. Progress is saved when the client reports playback after the configured interval, and when it reports a stop if that setting is enabled.

## Compatibility

Catalog builds target Jellyfin Server **10.11.0** and **12.0.0**. MP3 resume was tested with Jellyfin Web on a local **12.4** server. Resume depends on the client’s playback reporting and seek support. The plugin uses Jellyfin’s audio media type, which covers MP3, M4A, M4B, FLAC, and other formats your server recognizes as audio.

The plugin runs independently of Jellyfin Enhanced. Audio Resume is experimental. Verify playback on the clients you use, especially if another plugin also seeks during startup.

---

**Your library. Your progress. Your pace.** · [Wazurim](https://github.com/Wazurim)
