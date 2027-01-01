# How it works

```
microphone → capture → denoiser → automatic volume → color and gain → virtual cable → Discord, Zoom, games
                                                                    ↘ headphones (Listen to myself)
```

All audio is mono, 48 kHz, in 10 ms frames. Capture, processing and each output have their own thread.

For VB-Audio Virtual Cable, Tahimik duplicates the mono signal into 16-bit stereo and writes 10 ms buffers in WASAPI exclusive mode. This bypasses the shared playback mixer. If exclusive access fails, Tahimik reports the error and retries without switching to shared playback. Headphone monitoring and other outputs still use shared mode.

| File | Purpose |
|---|---|
| `windows/Denoisers.cs` | Profiles and the noise removal engines |
| `windows/Engine.cs` | Audio devices, threads, delay measurement, automatic volume |
| `windows/Tone.cs` | Color panel filters, echo and fader gain |
| `windows/Driver.cs` | VB-CABLE download, signature check and launch |
| `windows/Settings.cs` | Settings, log and sign-in startup |
| `windows/App.cs` | Startup, tray menu, reconnecting |
| `windows/Main.xaml`, `Main.cs` | The window and voice sample recording |
| `windows/Smoke.cs` | Command-line checks used by tests and screenshots |
| `installer/` | WiX installer and its artwork |

## Choosing the engines

Candidates were tested on speech mixed with loud music recorded in a real room, with the voice **5 dB quieter** than the music. ESTOI estimates how understandable speech is, from 0 to 1. "Music left" is measured while nobody speaks.

| Engine | ESTOI, male voice | ESTOI, female voice | Music left |
|---|---|---|---|
| Nothing | 0.56 | 0.55 | 0 dB |
| DPDFNet-2 (Balanced) | 0.82 | 0.88 | about -58 dB |
| **DPDFNet-8 (Loud music)** | **0.84** | **0.89** | about **-78 dB** |
| VoxLock alone | 0.70 | 0.80 | about -44 dB |
| **DPDFNet-8, then VoxLock (Voice Lock)** | **0.84** | **0.89** | about **-82 dB** |

At equal loudness, DeepFilterNet3 scored 0.87/0.89, GTCRN 0.81/0.84 and RNNoise 0.77/0.77, against 0.91/0.94 for DPDFNet-8. RNNoise is used for Lite because it needs about 1% of a thread.

With a second person talking 8 dB below the user, DPDFNet-8 removed only 8 dB of that voice. Voice Lock removed 28 dB in one test and 58 dB in the other.

These are small tests: two voices and one room. They guided the choices and are not a general benchmark.

Other findings:

- A bass filter before the engine did not make speech clearer, so there is none.
- VoxLock runs in 100 ms blocks on one thread. On two threads it finished sooner but used more processor time in total, because waiting threads spin.
- VoxLock rests after half a second of silence from DPDFNet-8. An idle Voice Lock then costs about the same as Loud music.
- No model runs while the user is muted, or while no app records from the virtual microphone, the window is closed and Listen to myself is off. The check runs every second, so the first second of a call can be silent.
- In a 56 second recording of one person talking and singing low, high and from soft to loud, neither stage cut more than 2% of the voiced audio. Gaps reported while singing came with an overheated processor, so the fix was less work and a slower automatic volume.
- Graphics cards were tried through DirectML on a Radeon RX 9060 XT. DPDFNet-8 used the same processor time as without it (44% of a core), because each 10 ms frame needs its own round trip. VoxLock dropped from 57% to 29%. So only VoxLock can use the card, and it is off by default. In a 20 second singing test, all of Voice Lock fell from 105% to 75% of a core. GPU and CPU output matched (correlation 0.994, no time shift).
- The GPU path (`windows/Gpu.cs`) loads a second ONNX Runtime from the `gpu` folder. Its file is renamed, because Windows treats two libraries with the same file name as one and the app crashes. If the card fails at the start or later, VoxLock restarts on the processor and the app shows a warning. A failure while talking causes a gap of about 1.5 seconds.
- The two Voice Lock models together need about 100% of one thread while someone talks, so each has its own.

## Delay

The displayed total is the age of the newest captured sample, plus every sample waiting in the denoiser and buffers, plus the output latency that Windows reports. Typical totals on the test PC were 48 ms for Lite, 90 ms for Loud music and 270 ms for Voice Lock.

A comparison of two simultaneous recordings through Steam's virtual microphone gave 152 ms where Tahimik showed about 88 ms. The difference includes the virtual driver and the recorder. VB-CABLE has not been measured yet.

Two audio devices never run at exactly the same speed. Each output changes its playback rate by up to 0.5% to keep its queue short without clicks.

## Known limits

- Voice Lock output contains frequencies up to 8 kHz, so it sounds a little less bright than the other profiles.
- Windows on ARM is not supported.
- Echo from your own speakers is reduced as noise. There is no separate echo canceller.
- If VB-CABLE is missing, Tahimik can use Steam's virtual microphone. Steam Remote Play may use that device at the same time.
