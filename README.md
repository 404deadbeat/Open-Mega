# Open-Mega

**One offline home for your retro games, on your own PC.**

Open-Mega is a Windows frontend for classic consoles. It scans your game folders, shows them as a clean
console-style library with pictures and descriptions, and plays them in its own built-in player. There is no
account, no store and no internet needed to play. It can also read game cartridges and discs through supported
USB hardware.

It is a free hobby project, built with C# / .NET, Avalonia and SQLite.

![The Open-Mega home screen: a library of systems, with a cartridge in the USB module shown at the top](docs/screenshots/home.png)

## Screenshots

On screen the app goes by its short name, **O-Mega**.

| | |
|---|---|
| ![Controllers: every controller plugged in, its player number and owner](docs/screenshots/controllers.png) | ![Emulators: add any emulator and choose which systems it plays](docs/screenshots/emulators.png) |
| **Controllers.** Every controller that is plugged in, which player it is, and who owns it. | **Emulators.** Add any emulator you like and choose which systems it plays. |
| ![Settings: USB hardware, controllers and display options](docs/screenshots/settings.png) | ![Add Games: point it at a folder of games, or add a disc from the drive](docs/screenshots/add-games.png) |
| **Settings.** USB hardware, controller and display options. | **Add Games.** Point it at a folder, or add a disc from the drive. |

## Open by design, not locked in

Open-Mega is built so that your hardware and your emulators stay yours.

- **Open use of Modules and Loader devices.** USB modules and loader devices (cartridge modules, controller ports,
  disc drives and cartridge readers) work with Open-Mega directly. You aren't tied to the maker's own app or
  ecosystem to use something you own. Open-Mega only sends the read commands those devices already use, and it
  never writes to a cartridge or touches a device's firmware.
- **Use any emulator you like, at your own discretion.** The 17 built-in cores are a convenience, not a
  requirement. In **Settings → Emulators** you can add any emulator program, choose which systems it plays, and
  decide which one wins when two play the same system. You can also point Open-Mega at your own RetroArch and its
  cores, or switch a system back to RetroArch at any time.
- **Your files stay where they are.** Open-Mega scans your folders and never moves or changes your games.
- **No protection is bypassed.** Open-Mega doesn't decrypt anything or get around copy protection. It plays games
  and reads cartridges and discs you own.

## Download

Get the latest build from the **[Releases](../../releases)** page. It is self-contained: unzip it, run
`OpenMega.exe`, and you're in. There's nothing to install and no other emulator is needed.

Requirements: Windows 10 or 11, 64-bit. A graphics card with OpenGL is needed for the 3D systems.

**You bring your own games and BIOS files.** Open-Mega doesn't include any, and it doesn't download them.

## What it does

### Your library
- Point it at your game folders. It finds the games, works out which system each one belongs to, and lists them.
  It reads `.zip` and `.7z` archives as well as disc images (`.cue`, `.chd`, `.iso`, `.pbp`, `.cdi`).
- Game pictures and short descriptions are filled in for you. The game lists (names, years, game codes and
  checksums for 24 systems) are built into the app, so naming works offline. Descriptions come from Wikipedia and
  are looked up quietly in the background, only while you aren't playing.
- A dashboard built for a TV and a controller as well as a mouse, with an on-screen keyboard.

### Systems
Nintendo: NES, Super Nintendo, Nintendo 64, Game Boy, Game Boy Color, Game Boy Advance, GameCube.
Sega: SG-1000, Master System, Genesis / Mega Drive, 32X, Sega CD, Saturn, Dreamcast.
Sony: PlayStation, PlayStation 2.
Others: TurboGrafx-16 / PC Engine, TurboGrafx-CD, Neo Geo, Atari 2600, Atari Lynx, 3DO, and Xbox (which starts
in a separate emulator program).

### The built-in player
Open-Mega runs [libretro](https://www.libretro.com/) emulator cores inside its own window, and 17 of them come in
the download. Each system can also be switched to RetroArch if you prefer it.

- **Save states** with slots and pictures, and in-game battery saves
- **Cheats**, and **patches** (IPS, UPS and BPS) applied in memory, so your game files are never changed
- **Rewind** and **fast forward**
- **Screen filters**: Original, Smooth, Crisp, Scanlines, CRT TV and Handheld LCD, plus screenshots
- **Disc swapping** for games on several discs
- **3D systems** through OpenGL: N64, PlayStation, Saturn, Dreamcast and GameCube
- Rumble on PC controllers, analog sticks, and sideways (rotated) games
- A BIOS folder per system. If a BIOS is missing, it tells you which file and where to put it before the game starts.

### Players and controllers
- Several **player profiles**, each with their own saves and states
- A **Controllers** screen that lists every connected controller, lights up the buttons you press, and lets you
  set which player it belongs to and what each button does in games
- PC (Xbox-style) controllers, plus the N64 and SNES controllers on supported USB hardware

### USB hardware
Open-Mega can talk to supported USB cartridge and disc readers. In the app they're called the **Module Loader**
and the **Operator Loader**.

- It shows what disc is in the drive and which cartridge is in the module.
- It can play a cartridge straight from the module, or save it to your PC and add it to your library.
- It recognises a SummerCart64 flash cart in the N64 module.
- It only ever sends the read commands the manufacturers' own apps send. It never writes to a cartridge, and it
  never touches firmware.
- Known limit: N64 cartridge *saves* can't be read reliably through the module, so save backups for N64 carts
  need a dedicated reader.

## Building from source

You need the .NET SDK (the project targets .NET 11).

```powershell
dotnet test tests/OpenMega.Tests
dotnet publish src/OpenMega.App -c Release -r win-x64 --self-contained -o publish
```

The emulator cores aren't in this repository because of their size and licences. If a folder named `Bundle`
sits next to the repository folder (so the repo is `.../Source` and the cores are in `.../Bundle`), its files are
packed into the build. Without it the app still builds, but you have to add cores yourself. You can get them from
the [libretro buildbot](https://buildbot.libretro.com/nightly/windows/x86_64/latest/), and `NOTICE.txt` in the
release download lists the 17 Open-Mega ships.

### Layout

| Folder | What's in it |
|---|---|
| `src/OpenMega.App` | The Avalonia app: screens, view models, the game launcher |
| `src/OpenMega.Core` | Library, systems, game lists, artwork and descriptions |
| `src/OpenMega.Libretro` | Loads libretro cores: video, sound, input, save states, cheats |
| `src/OpenMega.Hardware` | USB cartridge and disc readers |
| `src/OpenMega.Data` | The SQLite database |
| `tools` | Helper programs: game-list builder, hardware probes, artwork |
| `tests` | Unit tests |

`ROADMAP.md` lists what has been built and what's planned.

## Licences and credits

- Open-Mega itself is free. It has no licence file yet, so it is shared for you to look at and try, not for
  reuse.
- The bundled emulator cores each keep their own licences, and several allow **non-commercial use only**. So
  Open-Mega must never be sold with them. The full list, with sources, is in `NOTICE.txt` in the download.
- Game names, codes and checksums come from the [libretro database](https://github.com/libretro/libretro-database).
- The ViGEmBus driver installer in `src/OpenMega.App/ThirdParty` is a third-party project with its own licence.

Open-Mega is an independent project. It isn't affiliated with or endorsed by any console maker. All console and
game names are trademarks of their owners.
