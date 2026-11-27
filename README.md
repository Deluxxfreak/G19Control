# G19Control

**A standalone control platform for the Logitech G19 gaming keyboard.**

G19Control makes the Logitech G19 usable independently of the original Logitech software and extends its capabilities far beyond the classic LCD display.

From direct LCD control to macros, profiles and lighting, to plugins, screen mirroring and video playback: G19Control provides a central platform for controlling and extending the G19.

The project is developed independently and does not require Logitech Gaming Software or Logitech G HUB for its core functions.

---

## Features

### Hardware control
- Direct control of the 320 × 240 pixel colour LCD
- LCD brightness control
- RGB backlighting and M-state LEDs
- Support for all G1–G12 and M keys
- Direct handling of the eight LCD control keys
- Automatic device detection and reconnection

### Profiles and macros
- Profiles with individual device settings
- Freely assignable G keys
- Macro editor with recording function
- Keyboard and mouse actions
- Repeats, action chains and conditional flows
- Global hotkeys

### LCD and display
- Graphical LCD layout editor
- Custom pages based on JSON
- Text, image, GIF and video widgets
- Layers and conditional display
- Global layers with background detection
- Screen and window mirroring
- Video playback on the LCD

### Plugin system
- Dedicated C# plugin API
- Python-based LCD pages (run as an ordinary child process, not an OS sandbox; see the plugin note below)
- Drawing functions and direct frame access
- Input events and persistence
- Host events and global layers
- Optional audio output via the Windows host

### LGS compatibility
- Dedicated compatibility layer for older Logitech LCD applets
- Support for original x86 LCD applets
- x64 support, including AIDA64
- Multiple applets running at the same time
- Switching via the LCD controls

The LGS compatibility interface is separate from the new plugin API and should not be confused with it.

---

## Requirements

- Windows 10 or Windows 11, x64
- .NET 10 Desktop Runtime (or .NET 10 SDK when building from source)
- Logitech G19 gaming keyboard
- USB connection to the device

Administrator rights may be required for the initial driver setup. During normal operation G19Control does not require administrator rights and does not install drivers by itself.

LCD communication preferably uses the Logitech driver `LGPBTDD`. If that device node is not available, an existing libusbK binding can be used.

The G/M keys and lighting functions are addressed separately via the HID interface.

**Important:** G19Control terminates Logitech Gaming Software (LGS) on startup and while it is running, in order to prevent competing access to the device. Logitech G HUB is neither terminated nor modified.

## Installation

The 1.0 release is planned with two packages:

- **Installer:** `G19Control-1.0.0-x64.zip`
- **Portable:** `G19Control-1.0.0-x64-portable.zip`

No release artifacts are currently attached to GitHub Releases or Packages. Until the ZIP files are uploaded, these names describe the intended deliverables.

The installer sets up the required driver binding. If automatic setup cannot be verified, the prepared Zadig tool is used. The driver installation must then be explicitly confirmed by the user.

Detailed instructions are available in [`docs/INSTALLATION.md`](docs/INSTALLATION.md).

## Plugins and development

G19Control has its own plugin API (`G19Control.LcdSdk`, API version 1.4.0.0).

C# plugins can be supplied as self-contained plugin folders with a manifest and an entry DLL. The Python page format itself only needs a Python script and an optional JSON configuration; note the current restriction below before using it on Windows 10.0.26300 (26H2).

Example projects and examples:

- `samples/G19Control.SamplePlugin`
- Python examples are included in the release packages under `Plugins/` (`pr0gramm.py`).

The full API documentation is available in [`docs/plugins.md`](docs/plugins.md).

**Plugin security note:** C# plugins currently run with the rights of the G19Control host process. The plugin API is not a security sandbox. In the published build, Python pages run as an ordinary child process with normal user rights; this is process separation, not an OS sandbox, and the child can still access user resources. AppContainer-based sandboxing is implemented but blocked on Windows 10.0.26300 (26H2) with `Win32=575`, so it is not active in the published build. There is no automatic fallback to in-process execution.

## Building

The project uses .NET 10 and WPF.

```powershell
cd G19Control
dotnet build -c Release
```

More information:

- [`docs/BUILD.md`](docs/BUILD.md)
- [`docs/TESTING.md`](docs/TESTING.md)

## Technical background and test status

G19Control communicates directly with the USB, HID and LCD interfaces of the G19.

The LCD resolution is 320 × 240 pixels in RGB565 format. A complete frame is 154,112 bytes including the device header.

The full frame transfer has been verified on real hardware. The measured transfer time is about 7 ms per frame. A rate of 30 complete frames per second has been confirmed on the display.

Some functions have been tested directly on the device, others are covered by device-free tests. Not every implemented function has been fully accepted on real hardware.

The test logs therefore explicitly distinguish between hardware tests, automated tests and checks that are still open.

More information:

- [`docs/TESTING.md`](docs/TESTING.md)
- [`docs/KNOWN_ISSUES.md`](docs/KNOWN_ISSUES.md)
- [`docs/RELEASE_NOTES_1.0.md`](docs/RELEASE_NOTES_1.0.md)

## Security and privacy

The G19Control core has no network access.

Network communication is only intended for plugins that need it for their respective function.

G19Control contains no built-in tracking and no telemetry.

Plugins receive no direct hardware handles. Hardware communication remains the responsibility of the host. This architectural boundary is not a sandbox for trusted plugin execution.

Known limitations are documented in [`docs/KNOWN_ISSUES.md`](docs/KNOWN_ISSUES.md). The former security audit document is not part of the 1.0 source publication; use `docs/KNOWN_ISSUES.md` for the current list.

## License

G19Control is licensed under the **GNU General Public License v3.0 or later (GPL-3.0-or-later)**.

The full license text is available in [`LICENSE`](LICENSE). The written offer for source code under GPLv3 section 6 is available in [`SOURCE_OFFER.md`](SOURCE_OFFER.md).

Bundled third-party components retain their respective licenses. The corresponding license texts and notices are included in the release packages.

## Project status

G19Control is under active development. The core control platform is in operation on real G19 hardware and numerous functions have been verified directly on the device.

Some functions and extensions are still in acceptance testing or have documented limitations.

The project is developed independently and is not affiliated with Logitech.

**The goal is simple: the G19 should remain usable — and do more than its original software ever intended.**
