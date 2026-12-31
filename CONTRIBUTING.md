# Contributing

Keep the documentation in step with the code. Update these files in the same change:

| When you change | Update |
|---|---|
| Anything a user can see | `README.md`, the Guide in `windows/Main.cs`, `CHANGELOG.md` |
| Engines, tuning, threads or delay | `docs/HOW-IT-WORKS.md` |
| The window | Screenshots in `docs/` |
| Files in the data folder | The purge list in `installer/Tahimik.wxs` and `tests/installer.ps1` |
| Steps for another app | `windows/AppGuide.cs`, the table in `README.md` |
| A dependency or model | `notices/`, `models/fetch.ps1` |

Screenshots use example values:

```powershell
dist/Windows/Tahimik.exe --shot 0 Light docs/main.png
dist/Windows/Tahimik.exe --shot stats Dark docs/stats.png
```

Never commit recordings, voice samples or model files.

## Release

1. Set the same version in `windows/Tahimik.csproj` and `CHANGELOG.md`, and pass it to the installer and package scripts. Update the file name in `README.md`.
2. Run every command under **Build** in the README from a clean `dist/Windows` folder.
3. Try the MSI, the driver setup and Voice Lock by hand.
4. Upload the MSI and `dist/Tahimik.zip` to a GitHub release.

Keep the upgrade code in `installer/build.ps1`. Changing it breaks updates. The installer test uses a separate **Tahimik Installer Test** product, so your own installation is not touched.
