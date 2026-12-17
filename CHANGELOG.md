# Changelog

All notable changes to Accession Capture. Format follows
[Keep a Changelog](https://keepachangelog.com); versions follow
[Semantic Versioning](https://semver.org). Each version is a git tag (`vX.Y.Z`).

## [Unreleased]

## [1.4.2] — 2026-12-17

### Fixed
- **The box empties after a save** (#19). Since 1.3.0 there is one picture per case, but the case
  number still stayed in the box after a save, so a second tap saved the same case again. Now the
  box empties after each save, ready for the next case; the SAVED banner still names the file.
  Scanning the case just saved puts it back with an amber **ALREADY SAVED** note, so a second
  picture is still possible on purpose. With camera QR reading on, the label still under the
  camera no longer fills the box with the case just saved. Why: David, Dec 17: "When we take an
  image, the case did not go away."

## [1.4.1] — 2026-12-15

### Fixed
- **Settings fits short screens** (#17). Since 1.4.0 added the Zebra section, Settings could be
  taller than the screen, hiding **Save settings** and **Cancel**. The window is now never taller
  than the screen: the title and the buttons stay put and the settings between them scroll. Why:
  David, Dec 15: "menu is cut off in this screen size?"

## [1.4.0] — 2026-12-15

### Added
- **The Zebra DS9308 desk scanner can beep and light on save** (#14). Optional, off by default
  (Settings → Zebra desk scanner, with a **Test beep** button). With Zebra's Scanner SDK on the
  station and the scanner in USB SNAPI mode, the scanner beeps twice and lights green on SAVED, beeps
  three times and lights amber on a warning, and gives a long low beep and red on NOT SAVED, along
  with the PC's beeps. Without the SDK or scanner the app works as before. The self-test reports
  it. Set-up for IT, including the plain keyboard set-up that needs nothing installed:
  `docs/zebra-ds9308.md`. The beep codes can be changed in settings.json without a new build. Not yet
  tried on a real DS9308. Why: David, Dec 15: "We are planning to use a Zebra desktop scanner…
  We may need some tie-in with this application."

## [1.3.0] — 2026-12-15

### Changed
- **Specimens only: one MATERIALS button** (#13). The paperwork is no longer photographed, so the
  DOCS button (F3) is gone. Scan the case's label, lay the specimens under the camera, tap
  **MATERIALS** (F2): one picture per case, saved as `<case>_MATERIALS.jpg`. A station still on the
  old two buttons moves to the one by itself; endings changed by hand in Settings are kept. A second
  picture of the same case is still kept as `_2` with the amber warning. Why: David, Dec 15: "We will
  not need to capture the documents."

## [1.2.1] — 2026-12-01

### Changed
- **The scan gun comes first** (#11). Reading the label with the camera is now **off by default**:
  from about 20 in above the table the camera reads the 0.87 in CaseVu labels poorly. Scan the
  label, lay the samples under the camera, tap **MATERIALS** or **DOCS**, as before. The camera
  reading stays in Settings ("Fill the case number from the folder's QR code") for when larger
  labels arrive. A station that already has settings keeps its choice, so untick it there in
  Settings (once per Windows account). Why: David, Dec 1: "For now can we just use the scan gun."

### Fixed
- A desk scanner that reads all the time, reading the same label again, no longer replaces the
  green **SAVED** banner with "Case number scanned"; the same number again changes nothing (#11).

## [1.2.0] — 2026-11-27

Tested on the document camera (station test T1–T5, Nov 27): a real 0.87 in CaseVu label reads.

### Changed
- **Two touches per case** (#9). The scan-ending step and the single "Take picture and save"
  button are replaced by one big button per ending, **MATERIALS** (F2) and **DOCS** (F3): a tap takes
  the picture and saves `<case>_MATERIALS.jpg` or `<case>_DOCS.jpg`. The case number stays after a
  save, so both pictures of a case need one label; the next case's label replaces it. Two cases'
  labels in view block saving. Larger touch targets for the new touch screens. Endings are set in
  Settings (up to four). Why: David, Nov 27: "This is too many steps".

### Added
- The self-test reports how wide the smallest QR code in view is, and whether that is comfortable
  for reading; the test sheet has a real-size 0.87 in label (#9).

## [1.1.0] — 2026-11-27

Tested on the document camera with 1.2.0's station test (Nov 27).

### Added
- **The camera reads the folder's QR code and fills in the case number** (#7). Put the folder under
  the camera and the number appears; no hand scan needed (the scanner still works). If the box holds
  a different number from the folder in view, saving is blocked with a red banner naming both. Two
  QR codes in view fill nothing; the folder just saved does not refill the box; only QR codes are
  read, so slide-label codes are ignored. It can be turned off in Settings. Why: David asked for it
  to save the techs a step (Nov 26).
- `docs/test-codes.pdf`: made-up QR codes to test this at a station.

## [1.0.1] — 2026-11-25

Documentation only; the app is unchanged from 1.0.0.

### Added
- **Instructions for the accessioning techs** (#5): a guide with screenshots (`docs/user-guide.md`)
  and a one-page card to print for each station (`docs/station-card.pdf`). Why: David asked for
  end-user instructions after the 1.0.0 release (Nov 25).

## [1.0.0] — 2026-11-25

Tested on the Parallels Windows 11 VM against the test camera and the real share. Not yet run on
the lab PC, with a real scanner, or with the beeps heard (David chose to release; see #2).

### Added
- **Accession Capture as a Windows app** (#1), replacing the browser prototype. One .exe, no
  installer. Scan the case number, place the slides, and press **Take picture and save** (or F2):
  the picture is taken and saved as `<case><ending>.jpg` in one step. Esc clears.
- **One button instead of a second scan** (#3). The ending (for example `_Materials`) is set once in
  Settings rather than scanned for every case. Why: David asked to save steps (Nov 25).
- **Saves to the share without losing a picture.** Each picture is saved on this PC first, then
  copied to `\\nhv-fileserver\Cases` in the background, checked on the share, and only then removed
  from this PC. If the share is down, pictures wait and copy on their own; the top bar shows how
  many are waiting.
- **Never overwrites.** A name already on the share is saved as `_2` with a loud warning.
- Big green SAVED / red NOT SAVED banner with distinct beeps, a list of pictures saved this
  session, and a log of every save on this PC.
- Remembers the camera, the save folder and the file-name ending. Light, Dark or System appearance.
- `--selftest` checks the camera and the share from the command line.
