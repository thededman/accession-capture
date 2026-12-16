# Accession Capture

A Windows 11 app for an accessioning station: slides sit under a USB document camera, the tech
scans the CaseVu label with the scanner (gun or Zebra desk scanner), lays the case's specimens under the
camera, then taps **MATERIALS**: the picture is taken and saved as `<case>_MATERIALS.jpg` in one
touch. One picture per case. The case number stays after a save; the next case's scan replaces it. Reading the label with the camera is an option in
Settings, off by default: from about 20 in above the table the 0.87 in labels read poorly. The endings are set in Settings.

**For the techs:** [docs/user-guide.md](docs/user-guide.md), and a one-page card to print for the
station: [docs/station-card.pdf](docs/station-card.pdf).

It replaces the browser prototype (`docs/prototype/AccessionCapture.html`) and keeps its behaviour.

## Running it

One file, `AccessionCapture.exe`, no installer and no .NET install. Copy it anywhere on the station
(for example `C:\Tools\AccessionCapture\`) and pin it to the taskbar.

| Key | What it does |
|---|---|
| Scan case number (Enter or Tab from the scanner) | Fills in the case number; no picture yet, so the slides can be placed. A new scan replaces it; the same number again (a desk scanner reading a label still in view) changes nothing |
| Folder's QR code under the camera (only with "Fill the case number from the folder's QR code" on in Settings) | Fills in the case number by itself (only QR codes are read; two codes in view fill nothing). A number in the box that differs from the folder blocks saving with a red banner |
| MATERIALS (F2) button (one per ending; more endings can be added in Settings, F3...) | Takes the picture and saves it with that ending in one step; the saved picture stays on screen for 2 s; the case number stays |
| Esc | Clears the case number |

The endings (one button each, in order, up to four) are set in Settings ("Endings",
`_MATERIALS` only unless changed; a station still on 1.2's `_MATERIALS` and `_DOCS` moves to
`_MATERIALS` by itself, and endings changed by hand are kept).

The app keeps to the camera chosen in Settings. If it is unplugged, the screen goes black with NO
CAMERA and it waits for that camera: it never switches to another one (a laptop or room camera
would save pictures of the room under case numbers).

## How a picture is saved (never lost, never overwritten)

1. The full-resolution frame on screen when a button (or its F key) is pressed is encoded as JPEG (quality 92).
2. It is written to the **local spool** (`%LocalAppData%\AccessionCapture\spool`), flushed to disk
   and read back. Only then does the tech see the green **SAVED** banner.
3. A background thread copies it to the share (`\\nhv-fileserver\Cases` by default) under a temp
   name, reads it back (size and SHA-256), renames it into place **without replacing anything**,
   checks the size on the share again, and only then removes it from the spool.
4. If the share is down, pictures wait in the spool and retry (2 s, doubling to 60 s), oldest first.
   The top bar shows how many are waiting; they also go on the next time the app opens.
5. If the name already exists on the share, the picture is saved as `_2` (`_3`, ...) and the app
   warns loudly (amber banner and three rising beeps). A second scan of a name already used this
   session is warned about at once.

Sounds: one short high beep = saved; three rising beeps = saved with a warning; a long low buzz =
**NOT SAVED** (tap the button again).

## Files on this PC

| Where | What |
|---|---|
| `%LocalAppData%\AccessionCapture\settings.json` | Camera, save folder, endings, QR reading, appearance |
| `%LocalAppData%\AccessionCapture\spool\` | Pictures waiting for the share |
| `%LocalAppData%\AccessionCapture\spool\orphaned\` | Leftovers from a crash mid-save, kept aside (never uploaded, never deleted) |
| `%LocalAppData%\AccessionCapture\logs\capture-YYYY-MM-DD.log` | One tab-separated line per event: time, event, file name, size, result |

Log events: `SAVED-LOCAL`, `ON-SHARE`, `ON-SHARE-RENAMED`, `SHARE-RETRY`, `NOT-SAVED`, `ORPHAN`,
plus camera and start/stop lines.

## PHI

Pictures and case numbers are PHI. The app talks to nothing but the camera, this PC's disk and the
configured share: no telemetry, no update checks, no cloud calls. Never attach a picture or a real
case number to an issue or pull request.

## Self-test (for the station)

```
AccessionCapture.exe --selftest [--share \\server\folder] [--camera "name"] [--out report.json] [--keep]
```

Opens the real camera at full resolution, measures the frame rate, takes and encodes a picture,
then saves through the same spool and uploader code the app uses: a normal save, a second save of
the same name (must become `_2`), and a save while the share is unreachable (must wait, then copy).
Test files (`ACCESSION-CAPTURE-SELFTEST_*`) are removed from the share afterwards unless `--keep`.
Writes a JSON report to `%LocalAppData%\AccessionCapture\selftest-report.json`; exit code 0 = passed.

**Zebra DS9308 desk scanner:** works as a keyboard with no set-up in the app. Optionally, with
Zebra's Scanner SDK on the station and the scanner in USB SNAPI mode, the scanner itself beeps and
lights on SAVED, warnings and NOT SAVED (Settings → Zebra desk scanner). See
[docs/zebra-ds9308.md](docs/zebra-ds9308.md).

The by-hand checks the self-test cannot do (the scanner, the beeps, the screen) are in
[docs/station-test.md](docs/station-test.md).

## Why this stack

C# / .NET 10 with WPF, using Windows' own camera API (`Windows.Media.Capture`, Media Foundation:
the same pipeline as the Windows Camera app). It talks to UVC cameras natively, gets the camera's
full resolution and decodes MJPEG in Media Foundation, recovers from unplugging, and can share a
camera another app holds. It publishes as one self-contained .exe. (An exception to the NestJS +
React rule, approved by David on Nov 25 2026: a browser-based stack would reuse Chromium's camera
path and the prototype's limits.)

## Building

On any machine with the .NET 10 SDK (it cross-builds from macOS):

```
dotnet test
dotnet publish src/AccessionCapture -c Release -o publish
```

`src/AccessionCapture.Core` (spool, uploader, naming, settings, log) is plain .NET and fully tested,
including against a simulated flaky share. `src/AccessionCapture` is the Windows app.
