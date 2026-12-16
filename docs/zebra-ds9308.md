# Zebra DS9308 desk scanner: set-up for IT

The DS9308 is a hands-free (presentation) scanner: the tech holds the case's label under it and the
case number goes into Accession Capture. It can be set up two ways.

| | A. Keyboard (simplest) | B. Keyboard + scanner beeps on save |
|---|---|---|
| Scanner mode | USB HID Keyboard | USB SNAPI |
| Install on the PC | Nothing | Zebra Scanner SDK (CoreScanner) |
| Case number | Typed in by the scanner | Typed in by the SDK (keyboard emulation) |
| On SAVED / warning / NOT SAVED | The PC beeps | The PC beeps, and the scanner beeps and lights green / amber / red |

Start with A. It needs no software and no app setting. Move to B for the scanner beeps.

All set-up barcodes are in Zebra's [DS9308 Quick Start Guide](https://www.zebra.com/content/dam/support-dam/en/documentation/unrestricted/guide/product/ds9308-qsg-en.pdf)
and the full [Product Reference Guide](https://www.zebra.com/content/dam/support-dam/en/documentation/unrestricted/guide/product/ds9308-prg-en.pdf).
Zebra's free 123Scan tool can set the same options from the PC.

## A. Keyboard

1. Scan **USB HID Keyboard** (USB interface).
2. Scan **Add Enter Key** (so each scan ends with Enter).
3. Set **Timeout Between Decodes, Same Symbol** to about **3 seconds** (Product Reference Guide or 123Scan),
   so a label left under the scanner isn't read over and over.
4. Open Accession Capture, hold a test label (`docs/test-codes.pdf`) under the scanner: the number
   appears in the box. Reading the same label again changes nothing.

## B. Scanner beeps on save

1. Install the **Zebra Scanner SDK for Windows** (64-bit) from zebra.com on the station (needs admin).
2. Scan **USB SNAPI** (with or without imaging) from the Quick Start / Product Reference Guide.
   Keep the same-symbol timeout from step A3.
3. In Accession Capture: **Settings → Zebra desk scanner → tick "Beep and light the scanner…"**, Save.
   Open Settings again and press **Test beep**. The note should say *Connected: DS9308…*, and the
   scanner should beep twice and light green.
4. Hold a test label under the scanner: the number should appear in the box. The app switches on
   the SDK's keyboard emulation for this. If nothing appears, switch keyboard emulation on in Zebra's
   SDK sample app, or go back to A.
5. Run `AccessionCapture.exe --selftest`: the step *Zebra scanner beeps on save* should pass.

**To undo:** untick the setting and scan **USB HID Keyboard** again (set-up A). Scanning works without
the SDK. If the SDK or scanner is missing, the app carries on with the PC's beeps, and the log
(Settings → Open the log folder) has `ZEBRA` lines saying why.

### Beep and light codes

The codes sent for each outcome are in `%LocalAppData%\AccessionCapture\settings.json` under
`ZebraCodes`. They are Zebra's `SET_ACTION` values:
- beeps: 0–4 are one to five high short beeps, 15 is a low long beep;
- LEDs: 43/42 green on/off, 45/46 amber, 47/48 red.

The defaults are:
- SAVED: two high short beeps (1), green;
- warning: three high short beeps (2), amber;
- NOT SAVED: one low long beep (15), red, held twice as long.

If a code doesn't do what it should on the DS9308, change it there (close the app first); no new
build is needed.

**Not yet confirmed on a real DS9308:**
- that the SDK lists it;
- which of these codes it honours;
- that keyboard emulation types into the app.

Check these at the station with Test beep and a test label.
