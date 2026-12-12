# ScriptPrompter

Offline Windows teleprompter that follows the speaker's voice. .NET 10. Plan: https://claude.ai/artifact/N4PEojpzoydYMWKM8X32cP

## Product rules that the code must keep

- Fully offline: no internet calls at runtime; models ship with the installer. No cloud speech engines. The only network use is the opt-in phone remote (`Core/Remote`), which listens on the local network only, refuses callers outside private address ranges, needs the pairing key, and is off until the speaker turns it on; and the opt-in OSC show-control output (`Core/Osc`), which only sends UDP to this computer or a private local-network IP address (never a host name, so no DNS) and is off until the speaker turns it on.
- English only.
- Single user: the speaker presses start and the software follows; no operator. The phone remote is the speaker's own remote, not an operator console. Several speakers may take turns reading one script (speaker labels, `Script/ScriptSpeakers`) on the same shared microphone; tracking follows the words, not a voice, and there is still no operator.
- Keys & pedals (`Core/Input/HotkeyMap`) are the speaker's own pedal, clicker or Stream Deck sending key presses; system-wide registration is opt-in.
- One window on the computer's own screen; audio from an input on the same computer. The opt-in selfie mode (`MainWindow.Selfie`, `CameraRecorder`) also uses a webcam on the same computer and records camera and microphone to a local MP4 file only; it is off until the speaker turns it on and never uploads or streams. Recording never moves the script. The optional second-screen output (`OutputWindow`) only shows the prompter on another display attached to the same computer; all controls stay in the main window.
- Scrolling is driven only by matched script words, never by a timer. Pauses and ad-libs must not move the pointer. The one exception is the opt-in auto-scroll fallback (`Tracking/AutoScrollFallback`): off by default, it moves at the speaker's measured pace only while the microphone is down (or, in its "quiet" mode, while nothing at all is heard) and only after some reading since the last start or jump, and hands back to matched words as soon as the speaker is heard.

## Working in this repo

- `dotnet build`, `dotnet test`, then `dotnet run --project src/ScriptPrompter.Eval -- run` (the evaluation gate CI enforces).
- Any change to `ScriptPrompter.Core/Alignment` must keep the evaluation gate passing; report the scorecard before and after.
- Synthetic fixtures are generated: edit `src/ScriptPrompter.Eval/SyntheticSet.cs` or `eval/scripts`, then run `synth`. Do not hand-edit `fixtures/synthetic`.
- `eval/thresholds.json` `knownIssues` lists fixtures that are reported but do not fail the gate; remove an entry when it is fixed.
- Warnings are errors (Directory.Build.props).
- Real-audio check after aligner changes: `eval/get-models.sh`, `tts-synth --voice models/voice`, then `run --recognizer sherpa --model models/asr --fixtures fixtures-generated/tts`. Default model: NeMo FastConformer 80 ms (see docs/m1-model-comparison.md). For noise robustness also run `degrade` and the same `run` on `fixtures-generated/tts-noisy`.
- `SherpaRecognizer` does its own endpointing for silence and long utterances; sherpa rules 1 and 3 are disabled because a reset as speech restarts drops the first words.
- `models/`, `fixtures-generated/` and `results/` are git-ignored; never commit model files.
- The WPF app (`src/ScriptPrompter.App`) compiles anywhere (EnableWindowsTargeting) but only runs on Windows. Keep tracking logic in Core (`Tracking/TrackingSession`) where it is unit tested; the window should only render and route input.
- The app bundles `models/asr` at build time when it exists; it must never download at runtime.
