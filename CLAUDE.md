# Capsaicin: project guide for AI coding agents

## Overview
**Capsaicin** is a Windows 10/11 desktop media center for people who care about sound quality. It's built with **WPF (.NET 10, `net10.0-windows`, `win-x64`, self-contained)**, **NAudio 2.2.1** and **TagLibSharp 2.3.0**. It plays local FLAC, WAV, MP3, M4A, AAC, OGG, MP4, MKV and MOV files, streams internet radio and Jellyfin, and casts to UPnP/DLNA renderers such as the WiiM Ultra.

- Repository: https://github.com/fromcratetothepit/capsaicin
- Namespace, assembly and exe name: `Capsaicin` (`Capsaicin.exe`).
- User data: `%LocalAppData%\Capsaicin\`, which holds `library.json`, `CoverCache\` and `ArtistArt\`. `AppPaths.MigrateLegacyDataFolder()` moves the old `%LocalAppData%\StrugglzMedia` folder there on first run.
- Install location: `%LocalAppData%\Programs\Capsaicin\`.

The app was once called "Strugglz Media". That name only survives in migration code (`AppPaths.cs`, and `MigrateFromLegacyName` in `installer\SetupProgram.cs`), which keeps old installs working. Don't reintroduce it anywhere else.

---

## UI rules
- Branding is the smiling chili pepper (`CapsaicinLogo.jpg`, `CapsaicinIcon.ico`, which has 16–256px frames). Keep the glassy dark panels, rounded cards and pill buttons.
- Colors come from the theme system in `MainWindow.xaml.cs` (`ThemePalette[] Themes`): Cyber Spice, Habanero Glass, Midnight Teal, Ghost Pepper and Winamp '98 Classic. Use `DynamicResource` brushes (`Ink`, `Panel`, `Surface`, `Stroke`, `Accent`, `AccentWarm`, `Muted`, `SpiceBrush`) instead of hard-coding new colors, so every theme keeps working.
- Audio quality labels must be honest. Show "Bit-Perfect" only when `SignalPathInfo.IsBitPerfect` is true: WASAPI Exclusive is active, DSP is bypassed or flat, and volume is exactly 100%.

---

## Key files
- `App.xaml(.cs)`: startup; runs the legacy data-folder migration.
- `AppPaths.cs`: data folder location and migration.
- `MainWindow.xaml` / `MainWindow.xaml.cs`: the main UI and playback orchestration. This file is very large (about 3,500 lines); splitting it up is planned.
- `PremiumTheme.xaml`: control templates (buttons, sliders, list items, combo boxes).
- `AudioEqualizerEngine.cs`: the NAudio playback chain (`AudioFileReader` / `MediaFoundationReader`, then the 8-band `EqualizerSampleProvider`, then WASAPI).
  - `ExclusiveMode` uses WASAPI Exclusive at the source sample rate. It tries 24-bit, 24-in-32, 32-bit float, then 16-bit, and falls back to Shared with a reason.
  - `ExclusivePcmProvider` converts float samples to the DAC's PCM format exactly, without dither.
  - `GetSignalPath()` produces the signal path panel text.
  - Gapless: `PrepareNext(path)` opens the next file ahead of time; `GaplessSampleProvider` rolls into it when the current one ends (same sample rate and channels only) and raises `GaplessAdvanced`. Open/close is serialized by `engineLock`, and `openVersion` lets an in-flight open detect it was superseded.
- `AutoEqAnalyzer.cs`: FFT analysis of a song that returns 8 gentle EQ offsets (Auto-EQ). `MainWindow` adds them to the user curve (`autoEqOffsets`); the user curve in `currentEqGains` is never overwritten.
- `MediaTransportService.cs`: Windows System Media Transport Controls (volume pop-up and global media keys). Needs the `net10.0-windows10.0.19041.0` target.
- `LibraryStore.cs`: saves and loads `library.json` (`SavedLibraryState`). Also defines `AlbumGroup` and `ArtistGroup`, both of which load cover art and photos lazily.
- `AlbumArtwork.cs`: embedded art, folder art and online (iTunes) cover lookup with a disk cache.
- `ArtistArtwork.cs`: artist photos from the Deezer API, accepting exact name matches only, with a disk cache.
- `StationArtwork.cs`: radio station logos (SomaFM, Radio Browser) and SomaFM now-playing info.
- `MediaEntry.cs`: the track model and `IsValidMediaFile`, which filters out dot-files, `._` macOS forks and hidden or system files.
- `TrackDetails.cs`: TagLib tag reader, `.lrc` parser, MusicBrainz and LRCLIB clients.
- `NetworkCastEngine.cs`: SSDP discovery and UPnP/DLNA casting with an embedded HTTP server.
- `CdRipperEngine.cs`, `CdRipperWindow.xaml(.cs)`: bit-for-bit CD ripper with CRC verification.
- `JellyfinClient.cs`, `JellyfinDialog.xaml(.cs)`: Jellyfin connector. The API key is held in memory only and never written to disk.
- `MainWindow.Posters.cs`, `PosterCache.cs`: the Jellyfin poster grid. `ApplyMediaListLayout` swaps `MediaList` to the `PosterCard*` templates (MainWindow.xaml resources) while the Jellyfin filter is on. `MediaEntry.Poster` has no backing field on purpose: `MediaEntry` is a record, and a cached field would change its equality.
- `PhoneRemoteServer.cs`: phone remote served over the local network.
- DJ mode: `MainWindow.Dj.cs` hosts `DjPanel` over the stage (same grid cell as `HomePanel`, ZIndex 45) and stops the normal player; `LoadAndPlay` exits DJ mode. `DjEngine.cs`: two `DjDeck`s (whole track as 44.1 kHz stereo shorts, varispeed by interpolation, RBJ 3-band EQ that keeps filter state, echo, beat-synced armed starts) mixed through its own WASAPI Shared output. `DjAnalysis.cs`: BPM / beat grid / intro / outro detection and `DjTrackCache` (`dj-analysis.json`). `DjPanel.xaml.cs`: deck UI, Auto Mix transitions (blend / echo / cut), Auto DJ and the AI queue. `DjAiPlanner.cs` + `DjAiSettingsWindow.cs`: bring-your-own-key AI set planning (OpenAI, Gemini, Claude); keys via `Dpapi.cs`. DJ mode is never labelled bit-perfect.
- `MainWindow.Nav.cs`: decluttered layout: the ＋ Add menu (`AddSources_Click`), the header ⋯ menu (`HeaderMore_Click`), sidebar navigation (`Nav*_Click`, `UpdateNavStyles`) and the EQ panel toggle (`ApplyEqPanelState`; `BottomMetersRow` is 0 unless open). The old header pills and source buttons are collapsed, not deleted: code still sets their text.
- `MainWindow.Home.cs`: the Axon-style home screen (`HomePanel`) shown on the idle stage. It follows `VideoPlaceholderPanel` visibility (deferred, and only while `playingEntry` is null) and hides `PotVlcDeck` while up. Rows: Jump Back In (`recentPaths`, saved as `RecentPaths`), Heavy Rotation, Rediscover, Radio & Live TV.
- `IptvClient.cs`, `IptvDialog.xaml(.cs)`, `MainWindow.Iptv.cs`: Live TV from M3U playlists and Xtream Codes. Entries are remote `MediaEntry`s whose titles start with 📺 (live TV), 📻 (radio) or 🎬 (movie); `MediaEntry.Group` holds the channel group. Channel lists are kept in memory only (Xtream URLs contain the password). If the user ticks Remember, `IptvSourceStore.cs` saves the source to `livetv.json` with the Xtream password DPAPI-encrypted (CurrentUser), and `RestoreRememberedIptvAsync` reloads it quietly at startup. Capsaicin ships no channels.
- `installer\SetupProgram.cs`: one exe that acts as the installer, uninstaller and silent updater. It's compiled with the .NET Framework `csc.exe`, so it must stay **C# 5 compatible** (no string interpolation, no `?.`).
- `installer\Build-Installer.ps1`: packs the published app into `dist\Capsaicin-Setup.exe` and `dist\Uninstall-Capsaicin.exe`.

---

## Build and release
```powershell
dotnet publish -c Release -r win-x64 -o "bin\preview-premium-0.2-win-x64"
powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1"
```
Or double-click `Build.cmd` (build + install once) or `Watch.cmd` (auto-rebuild and install whenever a `.cs`, `.xaml`, `.csproj` or installer file changes). Both run `tools\Build-Capsaicin.ps1`.

In the app, **Check Update** applies the newest `dist\Capsaicin-Setup.exe` with `--silent-update`. Moving updates to GitHub Releases is planned.

---

## Must preserve
1. The dot-file and hidden-file filtering in `MediaEntry.IsValidMediaFile` and the folder scan, so `._*` files from external drives are never imported.
2. The DSP EQ, WASAPI Exclusive, and the honest signal-path labels.
3. Library persistence through `LibraryStore` and `AppPaths`.
4. The installer must keep `MigrateFromLegacyName`, so old installs get their shortcuts re-pointed to `Capsaicin.exe`.

## Changes
See `CHANGELOG.md`. Add an entry there for every user-visible change.

## Roadmap
1. Check Update downloads from GitHub Releases.
2. Split `MainWindow.xaml.cs` into focused services and views.
3. A virtualized album and artist grid, and a SQLite library.
4. ReplayGain, ICY radio metadata for all stations, and scrobbling.
