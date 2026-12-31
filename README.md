# TouchLink

![TouchLink on an iPhone](docs/preview.png)

Turns an iPhone into a wireless control panel for a Windows 11 PC. Everything runs on your own network; nothing goes through the internet.

## Set up
1. Download and run [`TouchLink-Setup.exe`](download/TouchLink-Setup.exe) (version 1.1.0). It isn't code-signed, so Windows SmartScreen may ask: choose **More info › Run anyway**.
2. TouchLink opens on its Pair page. Scan the code with the iPhone Camera and follow the steps in Safari (install the profile, switch on trust).
3. Add TouchLink to the Home Screen, open it from there, tap **Scan the code**, and point it at the PC again.

The PC app lives in the system tray. **Settings › Start with Windows** is off until you turn it on.

## Live view
The **Remote** tab shows your PC's screen with the mouse pointer on top, and works as the trackpad at the same time. Zoom from 1× to 4× (the view follows the pointer), switch monitors, or tap **Full** for a sideways full-screen view. It has no sound.

It's made for using the desktop, not for playing games: expect up to about 15 frames a second. Nothing is sent while the screen is still or the phone app is closed. The tray icon says when a phone is watching, and **See the screen and take screenshots** can be turned off per phone.

## Hardware-dependent features
| Feature | Needs | Otherwise |
|---|---|---|
| GPU temperature, hotspot, memory temp, clock, power, fan (RX 9070 XT) | AMD Adrenalin driver (`atiadlxx.dll`) | Load and video memory from Windows; other readings are left out |
| CPU temperature (Ryzen 7 7800X3D) | HWiNFO running with **Shared Memory Support** on | Shown as unavailable, with the reason |
| Board sensor temperature | Firmware that publishes an ACPI thermal zone | Left out |
| Brightness, contrast, input switching | An external monitor with DDC/CI turned on in its menu | The app says the monitor isn't accepting control |
| Extend / duplicate / second screen, change main display | Two or more displays | Windows refuses and the app says so |

CPU load, clock and memory work on any PC. TouchLink never invents a reading: if a sensor can't be read, it says so.

## Anti-cheat
* No kernel driver, service, overlay, hook, injection, or access to a game's process or memory. The usual Ryzen sensor drivers are blocked by some anti-cheats, so TouchLink does not include one.
* **Game Guard**: while a protected game or anti-cheat is running, the PC refuses remote mouse, keyboard, shortcuts, macros, live view and screenshots from every phone. It is checked again at each macro step and there is no off switch. Volume, media, launching and readings keep working without simulated input.
* It recognises Vanguard, Easy Anti-Cheat, BattlEye, EA Javelin, FACEIT, Ricochet, VAC titles, AntiCheatExpert, Hyperion and others by process or service name (`src/TouchLink/Guard.cs`). Add any other game's .exe on the PC under **Game Guard**.
* No outside program can promise what a particular anti-cheat will decide. Quit TouchLink from the tray if a game's rules forbid companion apps.

## Security
* Each PC makes its own certificate authority, limited to `.local` names and private addresses. Its key is encrypted for your Windows account (DPAPI).
* All control traffic is TLS 1.2 WebSocket. Port 47800 is plain HTTP and serves only the setup page and the public certificate.
* Pairing uses a one-time code valid for five minutes while the PC window is open; five wrong tries replace it. Each phone then holds a private key that can't be exported, and signs a fresh challenge every time it connects.
* Permissions are checked on the PC for every command. Revoking a phone disconnects it at once.
* There is no command that runs a shell, path or arguments. Phones can only open entries on the PC's own app list. Mouse and keyboard permission does give a phone the same reach as someone sitting at the PC, so turn it off for phones that don't need it.
* Only local-network addresses are accepted. Don't forward these ports on your router.

## Limits
* Windows blocks simulated input on the lock screen, UAC prompts and windows running as administrator.
* Media control sends play, pause and skip; it doesn't show track names.
* Some full-screen games and protected video appear black in screenshots and live view.

## Build
Backend: C# on .NET Framework 4.8, which is built into Windows 11, so there is no runtime to install. Interface: React and TypeScript.

Windows (Node 20+, .NET SDK 8+, NSIS 3): `powershell -File build.ps1`
Linux: `./package.sh` (needs `dotnet-sdk`, `mono-devel` for reference assemblies, `nsis`, Node)

`src/TouchLink` Windows app · `web` phone and PC interface · `installer` NSIS script · `tests` and `docs/TESTING.md` how it was tested
