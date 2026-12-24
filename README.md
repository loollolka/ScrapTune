# ScrapTune

English | [Русский](README.ru.md)

A Windows helper for the game **Rust**: game tweaks, graphics presets, binds, Windows optimization, Rust+ (alarms, smart devices, upkeep, a team chat bot, server map, 3D map), player tracking and Steam statistics. Everything it changes is backed up first and can be rolled back.

## Download

**[Download ScrapTune-portable.exe](https://github.com/loollolka/ScrapTune/releases/latest/download/ScrapTune-portable.exe)** (76 MB, Windows 10 or 11, 64-bit)

1. Put the file in any folder. There is nothing to install.
2. Run it. The file has no paid signature, so Windows may show "Windows protected your PC": click "More info", then "Run anyway". The SHA-256 of every file is in the release notes, and you can build the program yourself, see below.
3. Agree to the administrator prompt: Windows tweaks and hardware sensors do not work without it.
4. To update, close the program and replace the file. Your settings stay.
5. To remove it, roll back the tweaks you do not want to keep, delete the file and the folders `%APPDATA%\ScrapTune` and `%LOCALAPPDATA%\ScrapTune`.

There is also a small [ScrapTune.exe](https://github.com/loollolka/ScrapTune/releases/latest/download/ScrapTune.exe) (8 MB). It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

The program starts in English. To switch to Russian, open Settings → Language.

## Screenshots

| | |
|---|---|
| **Rust+: devices, team, chat bot**<br>[![Rust+](docs/rustplus-en.jpg)](docs/rustplus-en.jpg) | **Graphics presets**<br>[![Graphics](docs/graphics-en.jpg)](docs/graphics-en.jpg) |
| **Rust tweaks**<br>[![Rust tweaks](docs/tweaks-en.jpg)](docs/tweaks-en.jpg) | **Binds**<br>[![Binds](docs/binds-en.jpg)](docs/binds-en.jpg) |
| **Windows optimization**<br>[![Windows optimization](docs/optimization-en.jpg)](docs/optimization-en.jpg) | **3D map of an island**<br>[![3D map](docs/map3d-en.jpg)](docs/map3d-en.jpg) |

The server, devices and teammates in the pictures are made up.

## What is inside

- **Rust tweaks**: turn off distracting effects, less camera shake, faster menus and more. Written to `cfg/client.cfg`; Rust must be closed.
- **Graphics**: four presets (Performance, Combat, Balance, Quality) and each setting on its own.
- **Binds**: an editor for `keys.cfg` with a command catalog and ready-made binds such as auto run or auto craft.
- **Windows optimization**: HAGS, Game Mode, page file, power plan, services, MPO and more. Every tweak shows its current state, saves a backup first and can be undone.
- **Restore points**: one point keeps game settings, binds, Steam launch options and Windows settings together.
- **Rust+**: smart alarms, smart switches, cupboard upkeep, storage monitors, automations, team chat with a command bot (`!help`, `!pop`, `!craft`, `!timer`, `!upkeep`, `!spy` and others), a server map with teammates and a 3D terrain map.
- **Statistics and tracking**: Steam profile, hours, bans, K/D and accuracy, a risk score, and the session history of the players you follow.
- **Tools**: night brightness, Twitch Drops auto collect, camera codes, a server browser with wipe alerts.

## What you set up yourself

- **Rust+**: open the Rust+ section and press **Sign in with Steam**. The sign-in happens on the official Facepunch page and lasts 14 days, then you press the button again.
- **Statistics, Tracking and Servers** need a Steam Web API key. It is free: <https://steamcommunity.com/dev/apikey>.

Both are stored encrypted for your Windows user, only on your PC.

## Good to know

- On August 6, 2026 Facepunch [stopped sending](https://rust.facepunch.com/changelist/4044) shops, cargo, helicopters and the travelling vendor to Rust+. No program can show them through Rust+ any more. Their switches stay in the list, greyed out, in case the data comes back.
- The CPU temperature also needs the [PawnIO](https://pawnio.eu/) driver, which the sensor library uses. Without it you see a dash; the GPU temperature works without it.
- The program does not touch the running game: it edits config files, Windows settings and talks to Steam and Rust+.

## Building

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Double-click `build.cmd`. Both versions appear in the `dist` folder.

Every visible text is written in place as a pair, `Loc.T("русский", "English")` in C# and `{l:T Ru='…', En='…'}` in XAML, see `ScrapTune/Loc.cs`. The debug build can render every page to PNG on an empty data folder: `ScrapTune.exe --ui-demo --lang=en --pages=<folder>`.

## License

[MIT](LICENSE). Libraries: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

ScrapTune is not affiliated with or endorsed by Facepunch Studios. Use the Windows tweaks at your own risk.
