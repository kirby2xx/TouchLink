# How version 1.1.0 was tested

The build machine was Linux, so nothing here ran on a real Windows 11 PC, a real RX 9070 XT or a real iPhone. This is what did run.

| Suite | What it drives | Result |
|---|---|---|
| `tests/features.test.mjs` | The Windows program under Wine 9 on Microsoft's Windows CoreCLR 3.1: launching, audio, sensors, input, macros, displays, screenshots, live view, Game Guard, startup | 40 of 40 |
| `tests/security.test.mjs` | The same code on .NET 10 with real TLS and signatures: pairing, replay, revoking, permissions, limits | 20 of 20 |
| `tests/e2e.py` | The real interface in touch-emulated Chromium | 19 of 19, plus 4 of 4 over TLS |
| Installer | Silent install, upgrade, uninstall and the missing-.NET check in Wine | Passed |

## Stand-ins
* **AMD driver**: `fixtures/mock_adl.c`, compiled against AMD's own ADL headers. Proves the data layouts, not what a real 9070 XT driver reports.
* **Audio service**: `fixtures/mock_audio.cpp`, built on the Windows SDK interfaces, because Wine has no session list.
* **DDC monitor, HWiNFO, Steam and Epic libraries, protected games**: small fixtures in `fixtures/`.

## Running them
Compile `fixtures/` into `/tmp/fx`, run `tests/make-prefix.sh`, start the host with `tests/start-wine.sh`, then pass the token it prints to each suite.

## Test-only code
`TEST_WINE` and `TEST_LINUX` switch off parts the test host lacks (certificate store and signatures in Wine; DPAPI, tray and registry on Linux) and add a fake LAN address. The shipped .exe is compiled with neither.

## Not tested: check these on the PC
1. The shipped .exe on .NET Framework 4.8 itself: first start, certificate creation and Windows TLS.
2. An actual iPhone: profile install and trust, Add to Home Screen, the camera scanner, Safari.
3. Real sensors, monitors and per-app audio; the Start menu app list and icons.
4. The Windows Firewall rule, and games with live anti-cheat.
5. Lock PC, display modes with two monitors, changing the main display, media control while Game Guard is on.
6. Live view speed and picture on real monitors, including high-resolution and HDR ones.
7. `build.ps1`.

If something fails, the log is `%AppData%\TouchLink\touchlink.log`.
