# Changelog

All notable changes to Capsaicin. Newest first.

## 0.5.1 — 2026-11-27

### Added
- **Home screen.** When nothing is playing, the stage shows an Axon-style home page instead of the big logo: a
  greeting and library summary, **Shuffle Library** and **Browse Albums** buttons, and rows of cover cards:
  **Jump Back In** (last songs played, one card per album, with "Resume at" for long mixes), **Heavy Rotation**
  (most played albums), **Rediscover** (random albums, new each day) and **Radio & Live TV**. One click plays.
  The video control deck is hidden while the home screen is up. An empty library still shows the logo.
  Recently played songs are saved in `library.json` (`RecentPaths`, last 60).
  Code: `MainWindow.Home.cs`, `HomePanel` in `MainWindow.xaml`.
- **Live TV (M3U / Xtream).** A new **Live TV (M3U / Xtream)** button (also in File → Add Live TV) loads channels
  from an M3U playlist (link or file) or an Xtream Codes login. Channels show in the left list under the new
  **📺 Live TV** filter, with their group (News, Sports…) on the artist line, and search matches groups too.
  - Live TV and movies (📺 / 🎬) play on the video surface; IPTV radio (📻) goes through the audio engine and can be
    sent to the WiiM like other radio.
  - Xtream: prefers MPEG-TS output over HLS, shows account expiry and connection limit, and can optionally load
    movies (VOD). The password is kept in memory only; channels aren't saved to `library.json` because Xtream
    stream URLs contain it, so they need reloading after a restart (like Jellyfin).
  - Known limit: HLS (.m3u8) streams usually won't open in Windows' built-in player; the error says so.
  - Capsaicin ships no channels; users bring their own playlist.
  - Code: `IptvClient.cs`, `IptvDialog.xaml(.cs)`, `MainWindow.Iptv.cs`, `MediaEntry.Group`.
- **Gapless playback.** The next song is opened in the background a few seconds after a song starts, and the audio
  chain carries straight on into it when the current song ends. No device reopen and no gap.
  - Follows shuffle and the Up-Next Party Queue.
  - Needs the next track to have the same sample rate and channel count; otherwise it falls back to a normal
    track change (the DAC has to switch format anyway).
  - Local audio only. Radio, video and casting are unchanged.
  - Code: `AudioEqualizerEngine.PrepareNext`, `GaplessSampleProvider`, and `MainWindow.SchedulePrepareNext` /
    `OnGaplessAdvanced` / `LoadAndPlay(entry, engineAlreadyPlaying: true)`.
- **Windows media controls (SMTC).** Capsaicin appears in the Windows volume pop-up with title, artist, album and
  cover art, and media keys (play/pause, next, previous, stop) work from the keyboard, headsets and Bluetooth even
  while Capsaicin is in the background. Code: `MediaTransportService.cs`. The old `WM_APPCOMMAND` handling is kept
  as a fallback and only used if SMTC can't start.
- **Auto-EQ.** A per-song EQ correction added on top of the user's own curve. Before a song plays, about 24 seconds
  from the body of the track are analysed (FFT) and compared with a typical music spectrum; the 8 EQ bands get a
  gentle correction (scaled to 60%, at most ±6 dB, never more than +4 dB of boost). The user's curve is never
  overwritten, so switching Auto-EQ off restores it. Toggle: the **Auto-EQ** pill in the EQ panel; the setting is
  saved. Code: `AutoEqAnalyzer.cs`, and `MainWindow` (`autoEqOffsets`, `ApplyEqToEngine`).

### Changed
- **Roomier library list.** The five source buttons (Open File, Add Folder, Rip CD, Hi-Fi Radio, Jellyfin) are now a
  compact two-column block, and the scan status line is a single line with the full text in a tooltip, so more
  tracks are visible in the left panel.
- **Larger logo** on the empty-state screen (300 px with a soft glow, up from 76 px).
- The project now targets `net10.0-windows10.0.19041.0` (needed for the Windows media controls).
  `installer\Build-Installer.ps1` finds the newest Release build folder instead of a hard-coded one.

### Fixed
- **Skip/radio playback race.** Skipping while a radio station was still connecting could leave the stream playing
  with nothing owning it, while the UI showed "Playback failed". Opening and closing audio is now serialized in the
  engine (a version counter lets a superseded stream open dispose itself), late `MediaElement` failures are ignored
  while the DSP engine is playing, and the real error is kept and shown.
- **Album cover click did nothing.** Clicking an album that was already highlighted didn't update the left panel,
  and a leftover search or format filter could hide the whole album. The album's songs are now always shown, the
  list scrolls to the top, and a filter that would hide everything is cleared.

## 0.4.1 — 2026-11-18

- Menu bar, About and Preferences windows.
- Update checking from GitHub Releases (and from a fresh local `dist\Capsaicin-Setup.exe` on the developer PC).

## Earlier

- Renamed from "Strugglz Media" to Capsaicin (legacy data and shortcuts are migrated).
- WASAPI Exclusive, bit-perfect output with honest signal-path labels.
- First backup of the project.
