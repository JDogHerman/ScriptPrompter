# Recording test fixtures

Synthetic fixtures test the aligner, but only real recordings test the whole chain: your voice, your mic, your room and the speech engine. This guide covers what to record for M1.

## What a fixture is

A folder under `fixtures/recorded/<name>/` containing:

- `script.txt`: the script as written.
- `audio.wav`: the recording, **16 kHz, mono, 16-bit PCM**. WAV files are stored with Git LFS.
- `fixture.json`: every word actually spoken, with start and end times in seconds and the index of the script token it reads (`null` for ad-libs and filler).

```json
{
  "name": "gala-adlib-laptop-mic",
  "description": "Gala welcome with two ad-libs, built-in laptop mic, quiet room.",
  "tags": ["recorded", "adlib", "laptop-mic"],
  "script": "script.txt",
  "audio": "audio.wav",
  "words": [
    { "text": "good", "start": 1.02, "end": 1.31, "scriptIndex": 0 },
    { "text": "evening", "start": 1.31, "end": 1.74, "scriptIndex": 1 },
    { "text": "wow", "start": 5.10, "end": 5.42, "scriptIndex": null }
  ]
}
```

## What to record

Use the three scripts in `eval/scripts` to start with, then add your own. For each script, record these takes:

| Take | How to read it |
| --- | --- |
| clean | Word for word at your normal pace. |
| adlib | Add two or three asides of 5 to 15 words, then carry on where you stopped. |
| pause | Stop for 5 to 10 seconds twice, as if waiting for applause. |
| skip | Leave out a line or a paragraph. |
| jump-back | Stumble, say "sorry, let me go again", and repeat the previous line. |
| fast and slow | One take noticeably faster than normal, one slow and dramatic. |

Record each take on **both** the built-in laptop mic and a USB or headset mic, so we can find out whether the built-in mic is good enough. Note the mic and room in the description and tags. A few takes with a TV or music playing quietly in the background are useful too.

## How to record

Any recorder works if it can save WAV. Audacity is easiest: set the project rate to 16000 Hz, record in mono, then File > Export > Export as WAV (Signed 16-bit PCM). Leave about a second of silence at the start.

## Labelling word timings

Hand-timing every word is slow, so the plan is:

1. Run a forced aligner (for example WhisperX, or the Montreal Forced Aligner) on the recording to get word timings.
2. Map each heard word to its script token, marking ad-libs as `null`.
3. Spot-check skips, jump-backs and ad-libs by ear.

An `import` command in `scriptprompter-eval` that does steps 1 and 2 is planned for M1. Until then, record the audio and keep a note of what you changed in each take (where the ad-libs and skips are); that note is enough to label them later.
