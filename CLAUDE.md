# Strugglz Media — Project Guide for Claude & AI Agents

## Overview
**Strugglz Media** is a Windows 10/11 desktop media center built with **WPF (.NET 10, `net10.0-windows`, `win-x64`)**, **NAudio 2.2.1**, and **TagLibSharp 2.3.0**. It plays local FLAC, MP3, WAV, M4A, AAC, OGG, MP4, MKV, MOV, and streams from Jellyfin servers.

---

## Strict UI & Aesthetic Rules (DO NOT OVERWRITE)
The user specifically chose the **Deep-Teal / Cyber-Slate Glass** aesthetic (defined in `PremiumTheme.xaml` and `MainWindow.xaml`). **Never** revert this to a flat black or orange/amber theme.

- **Backgrounds**: `#0B1015` (`Ink`), `#121A22` (`Panel`), `#17222C` (`Surface`), `#0E151D` (Hero Stage)
- **Primary Accent**: `#5CE1C6` (`Accent` glowing mint-teal) and `BrandBrush` gradient (`#7AF5DA` -> `#4EC6B0` -> `#38988A`)
- **Warm Secondary Accent**: `#E6A15C` (`AccentWarm` for format badge border and right-side ambient stage glow)
- **Active Track Row**: Glowing teal capsule (`CornerRadius="11"`, horizontal `#2B5B61` -> `#19323A` gradient, `#8CF7E0` border, and glowing cyan dot `ActiveDot`)
- **Hero Stage**: Side-by-side layout (`CoverFrame` `290x290` rounded album art on the left, bold uppercase `TrackHeading` + `TrackArtistHeading` + `TrackSubHeading` + pill `FormatBadge` on the right over dual-radial ambient lighting)
- **System Audio Level**: 36-column segmented emerald-mint LED bar display (`#7EFAD4` to `#22C68A`) with floating coral-amber peak-hold caps (`#EA9A6A`)
- **Equalizer**: Interactive 8-band cubic Bezier spline graph on `EqCanvas` (`20`, `50`, `100`, `200`, `1k`, `2k`, `10k`, `20k`) with draggable nodes and preset switcher

---

## Key Project Files
- `MainWindow.xaml` & `MainWindow.xaml.cs` — Main UI, 36-band spectrum visualizer, interactive spline EQ, Album Cover Browser grid, and playback orchestration.
- `PremiumTheme.xaml` — WPF ResourceDictionary with all custom control templates (`SidebarButtonStyle`, `PlayButtonStyle`, `TransportIconButtonStyle`, `ListBoxItem`, `Slider`, `ComboBox`).
- `AudioEqualizerEngine.cs` — Real-time 8-band DSP Peaking EQ using NAudio (`AudioFileReader` -> `BiQuadFilter.PeakingEQ` x8 -> `WasapiOut` direct DAC output), Bit-Perfect Bypass mode, DAC device enumeration, and Roon-style Signal Path telemetry.
- `NetworkCastEngine.cs` — SSDP multicast network discovery and UPnP/DLNA `AVTransport` / `RenderingControl` hi-res audio streamer for **WiiM Ultra** and network receivers (includes embedded LAN HTTP byte-range server + `DIDL-Lite` metadata/artwork so the WiiM Ultra front screen displays album art and track info).
- `CdRipperEngine.cs` & `CdRipperWindow.xaml(.cs)` — dBpoweramp-style Bit-for-Bit Audio CD Ripper using Win32 `IOCTL_CDROM_READ_TOC` and `IOCTL_CDROM_RAW_READ` (2,352 bytes/sector), 2-pass IEEE CRC32 verification, single-sector retry recovery, MusicBrainz CD auto-tagging, and `RipVerificationLog.txt` generation.
- `LibraryStore.cs` — Saves/loads scanned tracks, folders, volume, shuffle, and EQ curve to `%LocalAppData%\StrugglzMedia\library.json`. Also defines `AlbumGroup` (with async cover art loading) and `ArtistGroup`.
- `MediaEntry.cs` — Track model and strict file filter (`MediaEntry.IsValidMediaFile`) that blocks `.-files`, macOS `._` resource forks, hidden/system files, `$RECYCLE.BIN`, and strips file extensions from displayed song titles.
- `AlbumArtwork.cs` — Reads and caches embedded and folder artwork (`cover.jpg`, `folder.jpg`, etc.) at full resolution (800px) and thumbnail resolution (220px).
- `TrackDetails.cs` — TagLibSharp tag reader, `.lrc` synchronized lyrics parser, and MusicBrainz / Cover Art Archive client.
- `JellyfinClient.cs` & `JellyfinDialog.xaml(.cs)` — Jellyfin server connector.
- `installer\SetupProgram.cs` & `installer\Build-Installer.ps1` — Builds the single-file installer (`dist\StrugglzMedia-Setup.exe`) and uninstaller (`dist\Uninstall-StrugglzMedia.exe`).

---

## Build & Installer Commands
Whenever you modify C# or XAML code, always update both the published binary and the single-file installer:

1. **Publish the app:**
   ```powershell
   dotnet publish -c Release -r win-x64 -o "bin\preview-premium-0.2-win-x64"
   ```
2. **Rebuild the Single-File Windows Installer & Uninstaller:**
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1"
   ```
   This outputs:
   - `dist\StrugglzMedia-Setup.exe`
   - `dist\Uninstall-StrugglzMedia.exe`

---

## High-Value Roadmap Features for Claude / Agents to Build Next
1. **Playlists & Favorites ("Liked Songs")**: Add a heart toggle on tracks and custom user playlists stored in `%LocalAppData%\StrugglzMedia\playlists.json`.
2. **Full-Screen Video Theater Mode**: Double-clicking `VideoSurface` when playing an MP4/MKV toggles borderless fullscreen with auto-hiding transport controls.
3. **Windows System Media Transport Controls (SMTC) & Global Media Keys**: Hook hardware Play/Pause/Next/Prev keys and Windows 11 volume flyout thumbnail/title.
4. **Automatic Online Lyrics (LRCLIB) & Cover Art Fetching**: Automatically fetch synchronized `.lrc` lyrics and cover art when local tags lack them.
5. **WASAPI Exclusive / Output Device Selector**: Let audiophiles pick their specific DAC/headphone output device in the UI.
