# Tahimik

A noise cancelling microphone for Windows, made for people who live with loud music, traffic, karaoke or a busy house. *Tahimik* means *quiet* in Filipino.

Tahimik listens to your real microphone, removes the noise on your PC and passes your clean voice to a virtual microphone that Discord, Zoom, OBS and games can use. Nothing is uploaded.

![The Microphone page with noise cancelling profiles](docs/main.png)

**[Download the latest release](https://github.com/jpmb0816/tahimik/releases/latest)**

## Set it up

1. Run **Tahimik-1.0.0-x64.msi**. Keep **Only me** unless every Windows account needs it. The installer is not signed, so Windows may show a warning. It includes the .NET runtime.
2. In Tahimik, click **Download and install**. This gets the free [VB-CABLE](https://vb-audio.com/Cable/) driver from VB-Audio. Allow the Windows prompt, click **Install Driver** in its window, then restart the PC.
3. Choose your real microphone.
4. In Discord, Zoom or your game, choose **CABLE Output** as the microphone. See [Use it in your apps](#use-it-in-your-apps).
5. Turn off noise suppression in that app. Two filters in a row can make your voice sound thin.

The **Guide** page in the app has the same steps and answers to common questions.

## Use it in your apps

**Guide → Set up your app** shows these steps with the exact microphone name on your PC, and a green check when an app connects. The name is **CABLE Output**, or **Tahimik Microphone** if you renamed it.

| App | Where to choose it | Also do this |
|---|---|---|
| Discord | User Settings → Voice & Video → Input Device | Set Noise Suppression to None |
| Zoom | Settings → Audio → Microphone | Set noise suppression to Low |
| Microsoft Teams | Settings → Devices → Microphone | Turn Noise suppression off |
| Google Meet | ⋮ → Settings → Audio → Microphone | Turn off noise cancellation |
| OBS Studio, Streamlabs | Settings → Audio → Mic/Auxiliary Audio | Disable your real microphone there |
| Voicemeeter | Hardware Input 1 → WDM | Keep its color and gain neutral |
| Steam | Settings → Voice → Voice Input Device | Turn off noise cancellation |
| Games | Settings → Audio or Voice Chat → Input Device | Restart the game if needed |
| Anything else | Windows Settings → System → Sound → Input | Restart the app |

Menu names can differ between versions. If the microphone is not listed, close the app completely and open it again.

## System requirements

| | Minimum | Recommended |
|---|---|---|
| Windows | 10 version 22H2, 64-bit | 11, 64-bit |
| Processor | 4 cores, about 2018 or newer (Intel Core i5-8400, AMD Ryzen 5 2600) | 6 cores, about 2021 or newer (Intel Core i5-12400, AMD Ryzen 5 5600) |
| Memory | 8 GB | 16 GB |
| Free disk space | 500 MB | 1 GB |
| Profiles | Lite, Natural, Balanced | All, including Loud music and Voice Lock |

Intel and AMD processors work. Windows on ARM does not. A graphics card is optional. **Hardware acceleration** uses any DirectX 12 card, but has only been tested on a Radeon RX 9060 XT. These levels are estimates from measurements on one Intel Core i7-12700K. Live stats warns you if a profile is too heavy for your PC.

Tahimik rests when no app is using the virtual microphone, when you are muted, and between words in Voice Lock. If your processor gets very hot, use **Balanced** and check the cooler. A processor that slows down from heat causes gaps in the sound.

## Profiles

| Profile | Use it for | Delay added by noise cancelling | Processor use* |
|---|---|---|---|
| **Lite** | Fans, hum, light noise | 10 ms | 1% |
| **Natural** | Turning the room down without sounding processed | 50 ms | 26% |
| **Balanced** | Calls and games on slower PCs | 50 ms | 26% |
| **Loud music** (default) | Loud music, traffic, parties | 50 ms | 53% |
| **Voice Lock** | Singing, TV or people talking near you | 150–210 ms | Like Loud music, plus about 55% of a second thread while you talk |

\* Share of one processor thread on the 20-thread PC used for testing.

Singing is a voice, so general noise removal can keep parts of it. **Voice Lock** learns your voice from a 10 second recording and removes the others. The recording is cleaned first, so you can make it while the music plays.

If music is much louder than you, move closer to the microphone. No filter can fully restore words that were buried.

## Everyday use

- **Listen to myself** plays the result in your headphones. Leave it off while streaming because a screen share can capture that playback. To silence all Tahimik output, mute in Tahimik.
- **VB-CABLE** uses exclusive playback to keep your voice out of shared desktop audio. If Tahimik cannot open it, select your headphones for playback in other apps and allow exclusive mode on the cable in Windows Sound settings.
- **Send clean voice to** is the virtual microphone by default. You can pick any other output, such as a Voicemeeter input, another virtual cable or headphones. Apps can only use it as a microphone if it is a virtual device. Tahimik does not rest while another output is chosen.
- **Live stats** shows the total delay, noise reduction, processor use, dropouts and a graph. Turn it off to save a little processor time.
- **Voice color and gain** works like the Color Panel and Fader Gain in Voicemeeter. Drag the dot left for a warmer voice, right for a clearer one, up for brightness, and near the top for echo. The fader goes from -60 to +12 dB, with a limiter against harsh clipping. If you also use Voicemeeter, keep its color and gain neutral.
- **Settings → Rename it to Tahimik Microphone** changes the name CABLE Output in other apps. The driver name, VB-Audio Virtual Cable, stays. The same button restores the original name. Uninstalling restores it too if you keep the driver.
- **Automatic volume** raises a quiet voice without raising the noise. It changes slowly, so singing keeps its soft and loud parts.
- **Settings → Hardware acceleration (GPU)** moves the heaviest part of Voice Lock to the graphics card. On the test PC, processor use while talking fell from 105% to 75% of a thread. The other profiles gain nothing, so they stay on the processor. If the card fails, Tahimik shows a warning and continues on the processor.
- **Tray icon**: click it to open the window. Right-click it for noise cancelling, mute, listening, hardware acceleration, profile, fader gain, voice color reset, microphone, output, live stats, startup, the guide, About and Exit. It turns gray when you are muted, noise cancelling is off or audio has stopped.
- Closing the window keeps Tahimik running in the tray.
- If a microphone is unplugged, Tahimik starts again when it returns.

![Live stats with example values](docs/stats.png)

The delay shown covers everything from the microphone to the virtual microphone. The driver, the receiving app and Bluetooth headphones add more that Tahimik cannot see.

## Install, update and remove

| Scope | Program folder | Administrator approval |
|---|---|---|
| **Only me** (default) | `%LOCALAPPDATA%\Programs\Tahimik` | No |
| **Everyone on this PC** | `%ProgramFiles%\Tahimik` | Yes |

- **Update** — Run the newer MSI with the same scope. Settings are kept.
- **Repair** — Run the same MSI and choose **Repair**.
- **Uninstall** — Use Windows Settings → Apps → Installed apps, or run the MSI and choose **Uninstall**. Both let you choose whether to delete your settings and Voice Lock sample too. Keep them if you plan to reinstall.
- **Remove the driver** — Run the MSI, choose **Uninstall** and keep **Also remove the VB-CABLE driver** checked. Uninstalling from Windows Settings asks the same questions. Allow the Windows prompt, click **Remove Driver** in the VB-CABLE window, then restart. Turn it off if another app uses the driver. Voicemeeter has its own. Silent uninstalls leave the driver installed.

For unattended installation use `msiexec /i Tahimik-1.0.0-x64.msi /qn`. Add `AUTOSTART=1` to start at sign-in, `DESKTOPSHORTCUT=1` for a shortcut, or `ALLUSERS=1 MSIINSTALLPERUSER=""` from an elevated prompt for all users. Removal is `msiexec /x Tahimik-1.0.0-x64.msi /qn`, with `PURGEDATA=1` to delete data.

## Privacy

Audio is processed in memory and never saved or sent. The only recording kept is the voice sample you make for Voice Lock, in `%LOCALAPPDATA%\Tahimik\voice.wav`. You can delete it in Settings. Tahimik uses the internet only when you ask it to download the driver.

## Build

You need Windows x64, the .NET 10 SDK and WiX Toolset 3.14. Run from the repository root:

```powershell
powershell -File models/fetch.ps1
dotnet publish windows -c Release -r win-x64 --self-contained true -o dist/Windows
powershell -File tests/audio.ps1
powershell -File installer/build.ps1 -Version 1.0.0
powershell -File tests/installer.ps1
powershell -File package.ps1
```

See [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) for the design, test results and known limits, and [CONTRIBUTING.md](CONTRIBUTING.md) for the release steps.

## License

[MIT](LICENSE). Bundled components keep their own licenses, listed in [notices](notices). VB-CABLE is donationware by VB-Audio. It is downloaded from its author and is not part of this project. If you find it useful, [consider paying for it](https://shop.vb-audio.com/en/win-apps/11-vb-cable.html).
