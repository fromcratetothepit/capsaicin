# Capsaicin: agent instructions

Read `CLAUDE.md` in this folder before making any changes.

## Guardrails
1. **The name is Capsaicin.** "Strugglz Media" may only appear in the migration code (`AppPaths.cs`, and `MigrateFromLegacyName` in `installer\SetupProgram.cs`).
2. **Keep audio labels honest.** Don't claim "bit-perfect" or "lossless" unless the signal path supports it (see `AudioEqualizerEngine.GetSignalPath`).
3. **Keep the dot-file filtering** in `MediaEntry.IsValidMediaFile` and the folder scan.
4. **Keep `installer\SetupProgram.cs` C# 5 compatible.** It's compiled with the .NET Framework `csc.exe`.
5. **Rebuild after code changes:**
   ```powershell
   dotnet publish -c Release -r win-x64 -o "bin\preview-premium-0.2-win-x64"
   powershell -NoProfile -ExecutionPolicy Bypass -File "installer\Build-Installer.ps1"
   ```
   Or the user runs `Build.cmd` / keeps `Watch.cmd` open, which does both (and installs) automatically.
6. **Back up to GitHub:** `git add .`, then `git commit -m "..."`, then `git push`.
