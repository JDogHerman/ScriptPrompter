# M3: noise robustness

Real recogniser (NeMo FastConformer 80 ms, sherpa-onnx) on the 13 text-to-speech scenarios, clean and with noise added by `scriptprompter-eval degrade`. Same thresholds as the fake gate (median lag 0.5 s, p95 lag 1.2 s, resume 1.2 s, no drift, at most 3 missed words). Real-audio runs are report-only.

| Condition | Pass | Mean WER | Median lag | Worst p95 lag |
| --- | --- | --- | --- | --- |
| Clean | 12 of 13 | 8.8 % | 0.23 s | 1.11 s |
| Pink noise, 10 dB SNR | 12 of 13 | 10.3 % | 0.25 s | 1.31 s |
| Crowd babble, 10 dB SNR | 6 of 13 | 14.9 % | 0.26 s | 1.84 s |
| Crowd babble 5 dB plus reverb | 0 of 13 | 46.6 % | 0.53 s | 9.50 s |

## What changed

- **Recogniser endpointing.** sherpa-onnx rules 1 (2.4 s of silence) and 3 (10 s utterance, silence included) reset the stream on their own clock, and a reset landing as the speaker started again dropped the first words. `SherpaRecognizer` now cuts long utterances 10 s after words start and resets on long silence only while the input is quiet. On the slow-pauses scenario resume went from 2.40 s to 1.30 s and mean clean WER fell from about 9.9 % to 8.8 %.
- **Aligner.** A single long, rare script word within six words resumes tracking after a pause. Joined-word matching is stricter (spelling score 0.85), which removed two false advances.

## Known limits

- **Clean, slow pauses (resume 1.30 s).** After a 10 s silence the model emits the first words about 1.3 s after speech starts. The aligner follows on the first word it gets.
- **Crowd babble at 10 dB.** Tracking holds (100 % within one line on 12 of 13) but p95 lag rises to 1.4 to 1.8 s because the recogniser hesitates. One scenario drifted one word: a mis-heard phrase left the pointer behind, and an ad-libbed "I" then matched the next script word.
- **Babble at 5 dB plus reverb.** The recogniser itself breaks down (WER up to 84 %); this is far noisier than a speaker at a desk microphone and is kept as a stress test. A close microphone is the fix here, not the aligner.
- Text-to-speech is not a person. These numbers need confirming with real recordings (see `docs/recording-fixtures.md`).
