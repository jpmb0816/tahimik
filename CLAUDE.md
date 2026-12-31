# Tahimik

Windows noise cancelling microphone. .NET 10 WPF app in `windows/`, WiX 3 installer in `installer/`.

- Update the documentation in every change. `CONTRIBUTING.md` lists which file goes with what.
- Build and test commands are in `README.md` under Build. Run `tests/audio.ps1` after any audio change.
- `docs/HOW-IT-WORKS.md` records why each engine and setting was chosen. Measure before changing them.
- Do not bundle VB-CABLE. Its licence does not allow it.
- Never commit recordings or voice samples.
