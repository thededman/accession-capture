# OCR trial (issue #21)

Can Windows' built-in text reader (`Windows.Media.Ocr`, offline, free) find the case number on the
paperwork? This folder is the trial only: none of it is in the app or on the stations.

- `forms/form-01.html` … `form-12.html`: mock requisitions marked **MOCK FORM FOR TESTING · NOT A REAL
  CASE**. Each has one made-up case number (`S99-…`/`R99-…`: real prefixes, year 99, so never a real
  case) at 8, 9, 10, 12, 14 or 18 pt, regular and bold, plus look-alike numbers to trip it up
  (dates, phone, MRN, `REQ 4471-2290`, `W123-456-789`). `forms/expected.csv` lists the right answers.
- `forms/mock-forms.pdf`: the same 12 forms to print and lay under the camera.
- `OcrTrial/`: a Windows console tool. It reads every `.png`/`.jpg` in a folder, finds anything shaped
  like a case number (letters, two-digit year, dash, 4–6 digits), and scores it against
  `expected.csv`: **right**, **none** (found nothing), **WRONG**, or **several**.

## Run it

```bash
dotnet publish tools/ocr-trial/OcrTrial -c Release -o <out>
```

Then, on Windows:

```
OcrTrial.exe <folder of pictures> expected.csv [--text]
```

`--text` also prints everything it read. Output is CSV: picture, expected, result, found,
fixed_by_rules (O→0, I→1, S→5 and the like, in digit places only), time in ms, picture size.

**Camera-like pictures** of the forms were made with headless Chrome at 100, 130 and 160 pixels per
inch (the Arducam at about 20 in gives roughly 130), each straight and tilted 4° with a slight blur:

```bash
chrome --headless --force-device-scale-factor=<ppi/96> --window-size=816,1056 \
  --screenshot=<file>.png "file://…/form-NN.html#<degrees>,<blur px>"
```

## Results

### 1. Camera-like pictures, Dec 17 2026 (Windows 11 VM, x64 under emulation)

72 pictures (12 forms × 3 sharpness levels × straight or tilted): **56 right, 16 found nothing, 0 wrong.**

| Print size | Straight | Tilted 4° |
|---|---|---|
| 8 pt | 4/6 | 0/6 |
| 9 pt | 5/6 | 2/6 |
| 10 pt | 6/6 | 4/6 |
| 12 pt | 6/6 | 5/6 |
| 14 pt | 6/6 | 6/6 |
| 18 pt | 6/6 | 6/6 |

- **12 pt and larger is reliable**, even tilted. At 10 pt and under it misses, mostly when the page is
  tilted.
- **The misses were "found nothing", never a wrong number.** The reader got close: `sgg-90101`,
  `99-90101` (letter lost), `R9900102` (dash lost), `S99-E101`. The strict pattern refuses these
  rather than guessing, which is what we want.
- A one-letter prefix can be lost: an earlier run with the made-up prefix `Z` lost the Z every time
  (`26-9103`). With the real letters S and R this happened once (`99-90101`).
- Each read took 50–100 ms on a whole page, so speed is not a concern.

### 2. Real camera

To do: the printed `mock-forms.pdf` under the Arducam at the station height, straight and at an angle,
in the room's normal light.
