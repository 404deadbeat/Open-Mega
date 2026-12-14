# Open-Mega

An offline emulator frontend for Windows, built with C# / .NET, Avalonia and SQLite. It runs
[libretro](https://www.libretro.com/) cores in its own player and can read cartridges and discs through
supported USB hardware.

## Download

Get the latest build from the [Releases](../../releases) page. It is self-contained: unzip it and run
`OpenMega.exe`. No install is needed.

You bring your own games and BIOS files. Open-Mega does not include any.

## Building from source

```powershell
dotnet test tests/OpenMega.Tests
dotnet publish src/OpenMega.App -c Release -r win-x64 --self-contained -o publish
```

## Notes

- The built-in game lists in `src/OpenMega.Core/GameLists` are generated from the libretro database
  (`tools/MakeGameLists.cs`).
- `ROADMAP.md` lists what has been built and what is planned.
- Third-party credits are in the build's `NOTICE.txt`.
