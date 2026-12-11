# M1: streaming model comparison

The default recogniser is the NVIDIA NeMo FastConformer transducer with 80 ms look-ahead, running through sherpa-onnx. It passes all 10 fixtures and keeps the scroll about 0.2 s behind speech, which is less than half the lag of the zipformer models.

Test setup: the 10 synthetic scenarios rendered as audio by an offline text-to-speech voice (`vits-ljs`), replayed in 100 ms chunks. Run on a 4-core Linux container with 2 recogniser threads, December 2026, with the M1 aligner. Lag is measured on the audio clock, so it includes the model's own latency but not CPU load.

| Model | Fixtures passing | Median lag | Worst p95 lag | Worst resume | Worst jump recovery | Mean WER | Real-time factor | Size |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| NeMo FastConformer, 80 ms (**default**) | 10 of 10 | 0.21 s | 0.91 s | 0.66 s | 1.99 s | 9.1% | 0.27 | fp32, about 450 MB |
| Zipformer en 2023-06-26 (int8) | 7 of 10 | 0.47 s | 0.88 s | 1.16 s | 2.27 s | 8.8% | 0.05 | about 70 MB |
| Zipformer en 20M 2023-02-17 (int8) | 4 of 10 | 0.39 s | 1.38 s | 1.16 s | 2.09 s | 10.7% | 0.02 | about 40 MB |

None of the three moved the pointer during an ad-lib or a pause (drift 0 on every fixture), and none had a lost-tracking event.

## Reading the numbers

- **Lag** is the user-visible measure. The NeMo model emits words every 80 to 100 ms; the zipformers emit in 320 ms chunks, which adds about 0.25 s.
- **WER** is the raw transcript accuracy. The aligner does not need a perfect transcript: the NeMo model mishears about 1 word in 11 and every fixture still passes.
- **Real-time factor** is CPU time per second of audio. 0.27 means the NeMo model uses about a quarter of 2 cores on this machine. That needs checking on a typical Windows laptop in M2. If it is too heavy, the 2023-06-26 zipformer is the fallback (5 times lighter, about 0.25 s more lag).
- **Size**: the NeMo model has no int8 version in the sherpa-onnx release, so it is the largest download. Quantising it is a possible later step.

## Caveats

- The audio is text-to-speech, not a person. It is clean and evenly paced. Real voices, laptop mics and room noise will raise WER. Recordings from the guide in `recording-fixtures.md` are the next test.
- Word times inside each line are estimated in proportion to word length, so per-word lag carries an error of roughly 0.1 to 0.2 s. Line-level timings are exact.
- The NeMo model's licence needs checking before it ships in an installer.

## Aligner changes made during M1

- Merged and split words ("lighthole" for "light hold", "to night" for "tonight") are matched by joining script or heard words just ahead of the position.
- After a filler or ad-lib word, a common next word ("I", "the") no longer advances the pointer on its own; a distinctive word or two matches does.
- Soundex sound-alike matching only applies to words of similar length.
- Ordinals ("25th") are spelled out ("twenty fifth").
- Distances are measured in spoken lines, so stage directions and blank lines no longer inflate drift.
