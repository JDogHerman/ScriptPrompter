# OSC show control

ScriptPrompter can send Open Sound Control (OSC 1.0) messages over UDP as the speaker moves through the script, so QLab, a lighting desk or a sound desk can follow along. It is off until the speaker turns it on under **Show control** in the toolbar.

## Settings

| Setting | Default | Notes |
| --- | --- | --- |
| Send to | `127.0.0.1` | An IP address: this computer, or a private local-network address (10.x, 172.16–31.x, 192.168.x, 100.64/10, link-local). Host names are refused so nothing ever looks up a name on the internet. A subnet broadcast address such as 192.168.1.255 works. |
| Port | `53000` | QLab's OSC port. |
| Address prefix | `/scriptprompter` | Start of the position and state addresses. Cue markers send their own addresses. |

Saved in `settings.json` as `OscEnabled`, `OscHost`, `OscPort`, `OscPrefix`.

## Messages

Sent only when something changes. When output is turned on, the full current state is sent once.

| Address | Arguments | When |
| --- | --- | --- |
| `/scriptprompter/running` | int 1 or 0 | Start or pause. |
| `/scriptprompter/state` | string `paused`, `following`, `holding` or `searching` | The reading-zone marker's colour changes. |
| `/scriptprompter/line` | int line number (from 1, as in the file), string line text | The current line changes. |
| `/scriptprompter/word` | int word number (from 1; 0 before the first), string word as written | The position moves. |
| `/scriptprompter/progress` | float 0 to 1 | The position moves. |
| `/scriptprompter/cue` | string cue label | Just before a cue marker's own message. |

## Cue markers

Write them in square brackets, on their own line or inside a line. Like all bracketed text they are shown but never tracked.

- `[CUE 12]` sends `/cue/12/go`, which starts cue 12 in QLab. Cue numbers can contain dots and letters (`[CUE 12.5]`, `[CUE A1]`).
- `[OSC /address arg arg …]` sends any message. Whole numbers are sent as int, numbers with a decimal point as float, `"quoted text"` and anything else as a string.

A marker fires:

- once the speaker has said the word before it (tracking only: clicks, arrow keys, the phone remote and edits never fire cues);
- when the speaker presses start right at it (a marker at the top of the script, or one the speaker moved to just before);
- once per pass. Moving back before it arms it again.

If tracking jumps forward more than 40 words at once (it lost its place and found it again further on), the markers in between are passed without firing, so a recovery never sets off a burst of cues.

## Not yet

- OSC input (start, pause or jump from a show controller).
- Sending to more than one target, or over TCP.
