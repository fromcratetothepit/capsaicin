# Strugglz Media — Agent Instructions (AGENTS.md)

Read `CLAUDE.md` in this directory before making any changes.

## Critical Guardrails
1. **Preserve the Deep-Teal / Slate Glass UI** (`PremiumTheme.xaml` and `MainWindow.xaml`). Never replace the `#0B1015` / `#121A22` / `#5CE1C6` mint-teal palette with flat black or orange/amber styles.
2. **Preserve Dot-File Filtering**: Keep `MediaEntry.IsValidMediaFile` and `FileAttributes.Hidden | FileAttributes.System` skipping in `ScanFolderAsync` so external drives (like `H:\`) never import `._*` or `.*` files.
3. **Preserve Real-Time 8-Band DSP EQ & Library Persistence**: Keep `AudioEqualizerEngine.cs` and `LibraryStore.cs` wired up in `MainWindow.xaml.cs`.
4. **Always Rebuild the Installer**: After compiling/publishing to `bin\preview-premium-0.2-win-x64`, run:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1"
   ```
   so `dist\StrugglzMedia-Setup.exe` and `dist\Uninstall-StrugglzMedia.exe` stay up to date.
