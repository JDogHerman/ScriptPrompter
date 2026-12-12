# ScriptPrompter

An offline Windows teleprompter that listens to you and follows along. It scrolls as you speak, stops when you pause or ad-lib, and picks up again when you get back to the script.

**Status: M3, robustness.** A single-window WPF prompter listens to the microphone and keeps the line being read on the reading-zone marker. Tracking is tested on clean and noisy audio (crowd babble, pink noise, reverb): [docs/m3-noise-robustness.md](docs/m3-noise-robustness.md). It runs fully offline. Tracking tests and model comparison: [docs/m1-model-comparison.md](docs/m1-model-comparison.md).

## Using the app

Every CI run on Windows publishes a ready-to-run build as the **ScriptPrompter-win-x64** artifact (open the run under Actions, scroll to Artifacts). Unzip it and run `ScriptPrompter.exe`. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). The speech model is inside the folder, so nothing is downloaded at runtime.

1. The quick start screen opens first. Click a recent script (or press 1 to 9, or Enter for the last one), open a file (Ctrl+O; .txt, .md, .docx, .pdf, .rtf or .html), or drop one on the window. For a last-minute read, paste the text into **Paste and go** and press Ctrl+Enter, or press Ctrl+V to use the clipboard: it loads and starts listening at once. Pasted scripts are kept in `%AppData%\ScriptPrompter\Pasted` and listed with the recent ones. Ctrl+N or **Quick start** brings the screen back.
2. Pick your microphone in the toolbar if it isn't the Windows default.
3. Press **Space** and start reading. The toolbar hides; move the mouse to the top to bring it back.

| Key or action | What it does |
| --- | --- |
| Space | Start or pause |
| Ctrl+N, Quick start | Recent scripts and paste and go; Esc goes back to the script |
| Click a line | Move there; tracking carries on from that line |
| Right-click a line, F2 | Edit that line (F2: the current line) without losing the place; Ctrl+S saves |
| Up / Down, mouse wheel | Back or forward one line |
| Page Up / Page Down | Back or forward five lines |
| 1, 2, 3 | When lost, jump to a numbered suggested line |
| Home | Back to the first line (starts a fresh rehearsal run) |
| Ctrl+Page Down / Ctrl+Page Up | Next section, or back to the start of this section (again for the one before) |
| Ctrl+J or Sections | Show or hide the sections list beside the script |
| Ctrl+K or Keys & pedals | Set keys for a foot pedal, presentation clicker or Stream Deck |
| Ctrl+R or Report | Rehearsal report for this run |
| Ctrl+D | Second-screen output on or off |
| Ctrl+M | Mirror the script left to right for teleprompter glass |
| Ctrl+Plus / Ctrl+Minus | Bigger or smaller text |
| F11 | Full screen (Esc to leave) |
| F9 | Start or stop recording (selfie mode) |
| Ctrl+] / Ctrl+[ | Scroll further ahead of your voice, or less (half a word per press, saved) |
| Ctrl+H | Change how the current word and line are marked |
| F1 or About | Version, build number and commit (the title bar shows them too) |

You can see past, present and future at a glance: words already said turn grey, the word just heard is marked in the accent colour with a band behind its line, and words still to come stay bright (Ctrl+H switches between word and line, word only, line only, or off). Stage directions in `[brackets]` or `(parentheses)`, and italic paragraphs in Word files, are shown in a different colour and are not tracked, whether they fill a line, sit inside one, or run over several lines (up to a blank line; an opening mark that is never closed counts as ordinary text). **Layout → Not spoken** chooses which marks count: turn parentheses off for scripts that speak them, or add `{braces}` and `<angle brackets>`. The reading-zone arrow shows how sure it is: amber while following, blue while you are off script and it is holding your place, red when it has lost the place and is listening for the script anywhere, grey when paused. The status bar says the same in words. The view glides through each line as you read it, aiming 2 words ahead of the last word it heard so the next line is arriving as you finish this one; it stops the moment you stop. Settings are saved in `%AppData%\ScriptPrompter\settings.json` (Ctrl+] and Ctrl+[ change how far ahead it aims). See the [project plan](https://claude.ai/artifact/N4PEojpzoydYMWKM8X32cP).

**Delivery marks.** Write cues into the script and they show up as small coloured markers while you read; they are never tracked, so they cannot move your place:

| Write | Shows |
| --- | --- |
| `[pause]`, `[beat]`, `[breathe]`, `[long pause]` | ⏸ PAUSE, ◦ BREATHE … |
| `[slow]`, `[slow down]`, `[faster]`, `[pick up]` | ▼ SLOW, ▲ FASTER … |
| `[smile]`, `[look up]`, `[to camera]`, `[louder]`, `[softer]` | ☺ SMILE, ↑ LOOK UP … |
| `//`, or a lone `/` between words | ⏸ PAUSE |
| `*word*` or `**several words**` (or bold in Markdown) | the words in bold, underlined |

Brackets or parentheses holding anything else are still stage directions, shown in the direction colour. A cue can be on its own line or inside a line.

**Recovery helper.** When the arrow turns red (lost the place), up to three lines where you might be are tinted and numbered: where the words you just said match the script, and the line after the last place it was sure of. Press 1, 2 or 3, or click a line, to go there; the highlights go as soon as it is following again. Nothing scrolls by itself.

**Second screen.** With a monitor under teleprompter glass plugged in, press **Second screen** (Ctrl+D): the script and reading-zone arrow appear alone, full screen, on that display, while this window keeps the toolbar and status bar. It is drawn live from the main view, so it always matches it. Under Text & layout pick which display it uses and mirror or flip it on its own (it starts mirrored left to right, for glass); the main window's mirroring is separate. Keep this window open (not minimised) while the output is showing.

**Live script edits.** Right-click any line (or press F2 for the line you are on) to fix it, even while listening. Tracking carries straight on: words before the change keep their place, and if you change the line you are reading, the place stays on the last word that is still there. Shift+Enter in the box splits a line in two. Ctrl+S saves: a .txt script is saved in place; anything else is saved as a new .txt file, so a Word file is never overwritten.

**Importing from Word, PDF and Google Docs.** Word (.docx), PDF, rich text (.rtf), web pages (.html) and Markdown are read on this computer, one line per paragraph. Formatting carries over as delivery marks: **bold** or underlined words become emphasis, paragraphs wholly in italics become stage directions, and a fully bold paragraph (a heading) stays plain. PDF lines wrapped by the page are joined back into paragraphs. For a Google Doc, use File > Download in Google Docs and open the downloaded file: Microsoft Word (.docx), PDF, Rich text (.rtf), or Web page (.html, zipped; open the .zip as it is). The app never connects to Google. A scanned PDF has no text in it, so it cannot be followed.

**Sections.** Press **Sections** (Ctrl+J) for a list of the script's headings beside it; the one you are in is highlighted, and clicking one jumps there (tracking carries on from that line). Headings are lines on their own in `[brackets]` or `(parentheses)`, such as `[INTRO]` (cue lines like `[pause]` are left out). Markdown headings (`# Intro`), Word paragraphs in a Heading or Title style, and web-page headings are imported as `[Intro]`, so they are listed too and are not expected to be read aloud. A script without headings lists its paragraphs instead. The list is never mirrored and never shown on the second screen.

**Foot pedals, clickers and Stream Deck.** These all send ordinary key presses, so Page Up/Down and the arrow keys already work with most pedals and presentation clickers. **Keys & pedals** (Ctrl+K) lets you give any key a job: press **Set key…** next to an action, then press the pedal or button. Actions are start or pause, next or previous line, five lines on or back, next or previous section, back to the top, show the sections list, scroll look-ahead and text size. For a Stream Deck, give a button a Hotkey action with a key nothing else uses (F13 to F24 are ideal). Media keys (play/pause, next and previous track) start and pause and move between sections out of the box. Tick **Also work when ScriptPrompter is not the window in front** to use them while, say, slides are in front; the keys are then taken from other apps until you untick it.

**Auto-scroll fallback (off unless you turn it on).** Under Text & layout, **Auto-scroll fallback** chooses what happens if the microphone cuts out mid-read. *Off* (the default) keeps the usual rule: only the words you say move the script. *Keep scrolling if the mic drops out* carries on at your recent pace (from the pace cue, 80 to 220 wpm) when the microphone is unplugged, fails, or sends nothing but digital silence for 2 seconds, and tries to reopen it every 2 seconds; the moment sound is back, your voice takes over again. A normal pause with a working microphone never triggers it. *Also keep scrolling if I go quiet for 4 s* adds a quiet spell as a trigger, for venues where the mic is unreliable; any words heard hand control back. It only kicks in after you have read some of the script since pressing Space or jumping, the status bar says when it is scrolling, and Space pauses as always. Lines it scrolled past are not counted as read in the rehearsal report. The quiet time can be changed with `FallbackQuietSeconds` in settings.json.

**Rehearsal report.** Each run (from opening a script or pressing Home) is recorded on this computer only. When you pause at the end of the script, or press Ctrl+R at any time, a report shows the total time (pauses left out), your average pace in words per minute, lines you skipped, where you ad-libbed or it lost your place and for how long, and lines you read noticeably slower or faster than your typical pace. Click an entry to go to that line; the report can be copied or saved as text.

**Pace and time cues.** The right of the status bar shows your pace in words per minute and the time left to the end of the script at that pace, measured from your last 45 seconds or so of reading (until then it estimates at 150 wpm). Set a **Target length** under Text & layout (for example `5` or `4:30`) and the same spot turns amber with "over target" when your pace says you will run long, blue when you will finish well early, and green when you are on time. It never moves the script: scrolling still follows only the words you say.

**Text & layout** in the toolbar sets the font, its weight and the side margins, and mirrors the script for a teleprompter rig: left to right for the reflection in the glass, and upside down as well if the monitor lies face up under it. Only the script area is mirrored; the toolbar and status bar stay readable.

**Phone remote** in the toolbar lets a phone on the same Wi-Fi control the prompter: start and pause, a line or five lines back or forward, back to the start, jump to a section (the `[bracketed]` lines, or paragraphs if there are none), scroll look-ahead and text size. It also shows the tracking status and the line being read. Turn it on, then scan the QR code with the phone's camera; there is no app to install, the page comes from ScriptPrompter itself. It is off until you turn it on, works on the local network only (nothing goes to the internet), and only answers phones that scanned the code. If Windows asks, allow ScriptPrompter on private networks. **New pairing code** in the same panel signs out every phone. The port (8765) can be changed with `RemotePort` in settings.json.

**Several speakers** (two hosts, a scene, a panel reading in turn) can share one script and one microphone. Start each part with the speaker's name in capitals and a colon, either before their words (`ALEX: Good evening`) or on a line of its own (`ALEX:`); the part runs on until the next name. Tracking follows the words, whoever says them, so it keeps up through every handover; the names are never expected to be said. With two or more speakers each name is drawn as a coloured tag, their lines carry a stripe of the same colour at the left edge, and the status bar (and phone remote) say who is speaking and who is next. **My part** in Layout shows the other speakers' lines smaller and dimmer, as cues, while tracking still follows everyone. Two people talking at once is not handled: the place holds until one of them is back on the script. One microphone picks up everyone; a microphone per speaker is not supported.

**Selfie mode and recording (off unless you turn it on).** For talking to a webcam: open **Selfie & record** and tick **Selfie mode**. The line you are reading moves up to just under the camera, in a narrow column (set the width, how far down the reading line sits, and whether the webcam is in the middle or a corner of the top edge), so your eyes stay near the lens. A small camera preview sits in the bottom-right corner (shown like a mirror by default; the recording itself is never mirrored), and the panel has the camera, exposure and focus (where the camera allows), resolution and frame rate (1080p at 30 fps if the camera has it, else the closest), and the folder to save in (Videos\ScriptPrompter to start with). Press **Record** or F9 to record camera and microphone to an MP4 file named after the script and the time; with **Start recording when I press Start** ticked (the default), pressing Space starts the take too. Pausing keeps recording, so a take stays one file; F9, opening another script, turning selfie mode off or closing the app stop it and finish the file. A red REC light shows the length of the take. The sound comes from the microphone chosen in the toolbar. Everything stays on this computer. If Windows blocks the camera, turn on *Let desktop apps access your camera* under Settings, Privacy & security, Camera. A pedal or Stream Deck key can start and stop recording too (Keys & pedals). The preview and REC light are never mirrored or shown on the second screen.

**Show control** in the toolbar sends Open Sound Control (OSC) messages over UDP to QLab or a lighting or sound desk as you speak. Turn it on and enter the show computer's IP address (127.0.0.1 for this computer) and port (QLab's is 53000). It sends `/scriptprompter/running 1|0` on start and pause, `/scriptprompter/state "paused"|"following"|"holding"|"searching"`, `/scriptprompter/line N "text"` when the line changes, and `/scriptprompter/word N "word"` and `/scriptprompter/progress 0..1` as you move; the prefix can be changed in the panel. Put `[CUE 12]` in the script to send `/cue/12/go` (start QLab cue 12) when you reach it, or `[OSC /any/address 1 2.5 "text"]` to send any message. A marker fires once you have said the word before it (a marker at the very top fires when you press start), never from clicks, keys or the phone, and not when tracking jumps far ahead after losing its place. Moving back before a marker arms it again. It is off until you turn it on and only sends to this computer or private local-network addresses, never the internet. See [docs/osc.md](docs/osc.md).

## Layout

| Path | What it is |
| --- | --- |
| `src/ScriptPrompter.Core` | Script parsing, text normalisation, the aligner, fixture format, fake recogniser, evaluator, key bindings (`Input/`), the phone remote's local server and page (`Remote/`), and OSC show-control output (`Osc/`). No UI, no audio; runs anywhere .NET 10 runs. |
| `src/ScriptPrompter.Speech` | Offline speech: sherpa-onnx streaming recogniser, WAV reading and writing, text-to-speech fixture renderer. |
| `src/ScriptPrompter.App` | The WPF prompter (Windows). Builds on Linux too, for CI. |
| `src/ScriptPrompter.Eval` | `scriptprompter-eval` command-line tool: runs fixtures and prints a scorecard. |
| `tests/ScriptPrompter.Core.Tests` | xUnit tests. |
| `eval/scripts` | Sample scripts used for synthetic fixtures. |
| `eval/thresholds.json` | Pass/fail targets for the evaluation gate. |
| `fixtures/synthetic` | Generated fixtures (timings, no audio), one per test category. |
| `eval/get-models.sh`, `eval/get-models.ps1` | Download the recogniser and text-to-speech models into `models/` (development and CI only; the app never downloads). |
| `docs/recording-fixtures.md` | How to record real test fixtures. |

## How tracking works

1. The script is parsed into display lines and normalised word tokens. Stage directions in `[brackets]` or `(parentheses)` and speaker labels like `HOST:` (also on a line of their own) are shown but not tracked, so speakers can take turns on one microphone.
2. A streaming speech recogniser emits words as they are heard: sherpa-onnx with the NeMo FastConformer 80 ms model, fully offline. A fake recogniser stands in for fast tests.
3. `WordAligner` matches heard words against a window of the script with a fuzzy, anchored Smith-Waterman alignment. Words that do not match (ad-libs, filler) never move the position. Getting back on script needs one distinctive word or two matches; jumps further away need 3 to 5 matched words.
4. `StreamingAligner` lets partial results move the view straight away, and commits on final results.

## Commands

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet build
dotnet test

# Score every fixture with a perfect fake recogniser (0.3 s latency); exits 1 if a target is missed
dotnet run --project src/ScriptPrompter.Eval -- run

# Same with recogniser errors: 10% substitutions, 5% deletions, 5% insertions
dotnet run --project src/ScriptPrompter.Eval -- run --sub 0.1 --del 0.05 --ins 0.05 --no-gate

# Word-by-word trace of one fixture, for debugging the aligner
dotnet run --project src/ScriptPrompter.Eval -- trace --fixture fixtures/synthetic/gala-adlib

# Regenerate synthetic fixtures after editing eval/scripts or the definitions in SyntheticSet.cs
dotnet run --project src/ScriptPrompter.Eval -- synth

# Real audio: download models, render the scenarios with text-to-speech, run the real recogniser
eval/get-models.sh            # or eval\get-models.ps1 on Windows
dotnet run --project src/ScriptPrompter.Eval -- tts-synth --voice models/voice
# (add --voice2 models/vits-vctk@1 to read the second speaker's part in another voice; @N picks a speaker of a multi-speaker model)
dotnet run --project src/ScriptPrompter.Eval -- run --recognizer sherpa --model models/asr --fixtures fixtures-generated/tts

# Noisy copies of those fixtures (pink noise, crowd babble, babble plus reverb), then the same run
dotnet run --project src/ScriptPrompter.Eval -- degrade
dotnet run --project src/ScriptPrompter.Eval -- run --recognizer sherpa --model models/asr --fixtures fixtures-generated/tts-noisy
```

Scorecards are written to `results/` as CSV and Markdown. CI runs the fake-recogniser gate and, in a second job, the real-audio evaluation (report-only for now, because the text-to-speech voice varies a little between runs), and posts the scorecards to the job summary.

## Metrics

| Metric | Meaning | Target |
| --- | --- | --- |
| Median / p95 lag | Time from a word ending to the pointer reaching it | 0.5 s / 1.2 s |
| Within 1 line | Share of 100 ms samples with the pointer within one line of the truth | 95% |
| Resume | Time to start scrolling again after a pause or ad-lib, at the same spot | 1.0 s |
| Jump | Time to re-lock after a skip or a jump back | 3.0 s |
| Drift | Lines the pointer runs ahead while you are off script or silent | 0 |
| Lost | Times the pointer is more than a line wrong for over 5 s | 0 |
| Missed | Script words the pointer never reached | 3 or fewer |
