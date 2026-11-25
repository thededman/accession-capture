# Changelog

All notable changes to Accession Capture. Format follows
[Keep a Changelog](https://keepachangelog.com); versions follow
[Semantic Versioning](https://semver.org). Each version is a git tag (`vX.Y.Z`).

## [Unreleased]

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
