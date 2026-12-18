# Changelog

All notable changes to Capsaicin. Newest first.

## 0.6.0 — 2026-12-12

### Changed
- **Decluttered main window** (Axon-style).
  - Header: the row of pills (Theme, Phone Remote, Rip CD, Album Covers, Sleep, Mini-Player, Check Update) is now one
    **⋯** menu next to a **⚙ Preferences** button. **Play On** stays. Search moved to the middle of the header.
  - Sidebar: the six source buttons are now one **＋ Add Music & Sources** menu (Open File, Add Folder, Rip CD,
    Hi-Fi Radio, Live TV, Jellyfin). Navigation is Home, Songs, Albums, Artists, Playlists, Radio, Live TV, Jellyfin;
    Radio / Live TV / Jellyfin open their add dialog when empty. New **📻 Radio** filter.
  - The Scoville meter and Equalizer & DSP row are hidden until you click **EQ** in the player bar.
    Theater mode's audio party view still shows them.
  - **Home** in the sidebar shows the home screen even while music plays; it stays up across track changes until
    you pick something (a card, a song, Now Playing, Songs/Albums/…).
  - The old header and sidebar buttons are kept in the XAML but collapsed, because code still updates them.
  - Code: `MainWindow.Nav.cs`, `MainWindow.Home.cs` (`homeRequested`).

### Added
- **🎧 DJ mode.** A **🎧 DJ** button next to EQ swaps the stage for two decks (same window; ✕ Exit DJ Mode goes back).
  - Drag songs from the song list onto a deck (card or waveform), or double-click them: they go to the deck marked
    **⬇ NEXT SONG LOADS HERE** (click a deck to choose it; it flips to the free deck after each load). Right-click →
    Load to DJ Deck A / B also works. Each song is analysed for BPM, beat
    grid, intro and outro (pure C#, cached in `dj-analysis.json`).
  - Per deck: play, CUE (right-click sets the cue), SYNC (tempo + beats, half / double time aware), tempo ±16%,
    3-band EQ with kill, volume, 🎲 Pick next (finds a song close in tempo). Scrolling waveforms with beat and bar
    lines, bass tinted, and a whole-track overview you can click to jump; the outro is shaded.
  - Crossfader. **⚡ Auto Mix** picks the transition: a beat-locked blend with a bass swap when tempos are within
    ~8%, otherwise an echo-out; the new song starts exactly on the bar. **🎲 Auto DJ** keeps picking and mixing songs
    by itself, mixing out where each song winds down.
  - **✨ AI DJ**: connect your own ChatGPT (OpenAI), Gemini (Google) or Claude (Anthropic) API key in ⚙ AI DJ Settings
    (saved DPAPI-encrypted in `dj-ai.json`). Type a vibe; the AI plans a 10-song set from your library with a
    transition style per song, and Auto DJ mixes it. Only titles, artists, albums and BPMs are sent.
  - Works with any speakers; no headphones needed. Layout adapts: Deck A | mixer | Deck B on wide screens (1500+ px),
    mixer under the decks on normal screens, everything stacked on small laptops. Waveforms only redraw when they move,
    and the redraw timer never runs ahead of mouse clicks. DJ mode has its own output
    (WASAPI Shared on the chosen device) and stops the normal player; tempo changes mean it's never bit-perfect.
  - Code: `MainWindow.Dj.cs`, `DjPanel.xaml(.cs)`, `DjEngine.cs`, `DjAnalysis.cs`, `DjWaveformView.cs`,
    `DjAiPlanner.cs`, `DjAiSettingsWindow.cs`, `Dpapi.cs` (shared with Live TV's remembered password).
- **Jellyfin poster grid.** With the ☁ Jellyfin filter on, the left list shows movie and show posters in a card grid
  (title and year under each) instead of a list of names. Episodes show their series poster and songs their album
  cover; items without art show the chili placeholder. Double-click to play, right-click menu and a "▶ Playing" badge
  work as before. Every other view keeps the normal list. Code: `MainWindow.Posters.cs`, `PosterCache.cs`,
  `JellyfinClient.GetPosterUrl`, `MediaEntry.PosterUrl` / `Poster`, poster templates in `MainWindow.xaml` resources.
- **Remember Live TV.** A new **Remember this and reload my channels when Capsaicin starts** box in Add Live TV.
  When ticked, the M3U link/file or Xtream login is saved to `%LocalAppData%\Capsaicin\livetv.json` and the channels
  reload quietly in the background at startup (no view switch; a failure only shows in the status line). The Xtream
  password is encrypted with Windows DPAPI for the current Windows account, never stored in plain text, and is filled
  back into the dialog next time. Untick the box and load again to forget it. Channel lists are still not saved
  (their URLs contain the password). Code: `IptvSourceStore.cs`, `MainWindow.Iptv.cs` (`LoadIptvChannelsAsync`,
  `RestoreRememberedIptvAsync`), `IptvDialog`.
- **Refresh from Tags** (button in the Artist/Album showcase, and Edit → Refresh Artists from Tags). Reads every song's
  Album Artist tag in the background and groups artists by it; songs without one keep the folder name. Saving tags in
  the tag editor now regroups that song right away. Saved as `TagArtists` in library.json (`MediaEntry.TagArtist`).
- **Merge / Rename Artist.** Right-click an artist in Artists (or Edit → Merge / Rename Artist) and choose what it
  shows as, e.g. "(həd) p.e" → "(hed) p.e." to combine two folder spellings into one artist. Only changes how
  Capsaicin groups and shows the name; files and folders are untouched. Saved as `ArtistAliases` in library.json.
  Code: `MainWindow.Artists.cs`, `MediaEntry.ArtistAliases` / `ResolveArtist`.
- `Build.cmd` (build + install once) and `Watch.cmd` (auto-rebuild + install on every source change), using
  `tools\Build-Capsaicin.ps1`.

### Fixed
- **Renamed files** (for example by a tag editor that renames files to match their tags) failed with "The system cannot
  find the file specified". Playing a song whose file is gone now re-checks its folder, swaps in the renamed files
  (matched by track number, then title), keeps likes / play counts / resume points / artist tags, and plays the song.
  Code: `MainWindow.Relink.cs`.
- **Edit Track Tags** opened behind the Artist/Album showcase and the home screen, so nothing seemed to happen. The tag
  editor now sits on top, and with no song selected it explains what to do instead of doing nothing.
- **Library could be wiped on restart.** While the saved library was still loading at startup, restoring a setting
  (Tube Warmth, Crossfeed, Auto-Level...) triggered a save that wrote a library with no songs, streams, likes or play
  counts. Normally the save on exit covered it, but any force-close (installer update, crash, Task Manager) lost the
  library. Now nothing is saved until the library has fully loaded, closing and updating save synchronously, and the
  last good library is copied to `library.backup.json`. `Build.cmd`/`Watch.cmd` close Capsaicin normally before installing.
- **Library could be wiped on restart.** While the saved library was still loading at startup, restoring a setting
  (Tube Warmth, Crossfeed, Auto-Level…) triggered a save that wrote a library with no songs, streams, likes or play
  counts. Normally the save on exit covered it, but any force-close (installer update, crash, Task Manager) lost the
  library. Now nothing is saved until the library has fully loaded, closing and updating save synchronously, and the
  last good library is copied to `library.backup.json`. `Build.cmd`/`Watch.cmd` close Capsaicin normally before installing.
- The video controls deck (Speed, Loop, Frame Step, Subtitles, Aspect, Rotate, Snapshot, Theater) only shows while a
  video is on screen, not during music or radio.
- Radio stations no longer say "Unknown Artist": the station name is the heading, the channel group or "Internet Radio"
  is the artist line, and "Live stream" the subtitle (SomaFM still shows the current song).
- Home summary says "1 station" instead of "1 stations & channels".
- The pepper logo from the empty stage showed through on top of the home screen. It's now hidden while the home screen is up.
- Right-click and pop-up menus (track list, ＋ Add, the header ⋯ menu) had Windows' white icon column down the left side.
  They now use a dark rounded frame that matches the theme (`ContextMenu` style in `PremiumTheme.xaml`).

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
