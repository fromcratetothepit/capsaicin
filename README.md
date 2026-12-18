# Capsaicin 🌶

A Windows 10/11 media center for people who care how their music sounds.

Capsaicin plays your local library (FLAC, WAV, MP3, M4A, AAC, OGG) and video (MP4, MKV, MOV), streams internet radio and Jellyfin, and casts to network players such as the WiiM Ultra.

## Features

- **WASAPI Exclusive output.** Bit-perfect playback straight to your DAC at the file's own sample rate, skipping the Windows mixer.
- **Signal path view.** Shows exactly what happens to the audio between the file and the speaker.
- **8-band EQ.** A draggable curve, presets, tube warmth, headphone crossfeed and a volume leveler, all of which can be fully bypassed.
- **Auto-EQ.** Listens to each song before it plays and adds a gentle per-song correction on top of your own EQ curve.
- **Gapless playback.** The next song is lined up in the background, so albums flow without a gap (when the sample rate matches).
- **Windows media controls.** Song info and cover art in the Windows volume pop-up, and media keys that work from the background.
- **Album and artist showcases.** Browse by cover art and artist photo, with online cover lookup for albums missing art.
- **Internet radio.** Station logos, plus live "now playing" and album art for SomaFM.
- **Network casting.** UPnP/DLNA streaming with cover art to WiiM and other renderers.
- **Jellyfin.** Browse and play your Jellyfin server.
- **CD ripper.** Bit-for-bit ripping with verification and MusicBrainz tagging.
- **Phone remote, synced lyrics (LRCLIB), sleep timer, A-B loop and mini-player.**

See [CHANGELOG.md](CHANGELOG.md) for what changed and when.

## Build

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
dotnet publish -c Release -r win-x64 -o "bin\preview-premium-0.2-win-x64"
powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1"
```

The installer is written to `dist\Capsaicin-Setup.exe`.

Shortcuts (double-click in the project folder):

- `Build.cmd` builds once, then installs the new build and restarts Capsaicin.
- `Watch.cmd` stays open and rebuilds + installs a few seconds after any source file changes.

Both run `tools\Build-Capsaicin.ps1`.

## Notes

- Capsaicin is unsigned, so Windows SmartScreen may warn on first launch.
- In WASAPI Exclusive mode, other apps can't play sound on the same device while Capsaicin is playing.
- The Jellyfin API key is kept in memory only and is never saved to disk.
