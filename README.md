# ScrapTune

A Windows helper for the game **Rust**: game tweaks, graphics presets, binds, Windows optimization, Rust+ (alarms, devices, team chat bot, server map, 3D map, vending machines), player tracking and Steam statistics.

Interface in **English** and **Russian** (Settings → Language; by default it follows the Windows language). Dates and times follow your Windows regional settings.

[Русская версия ниже](#scraptune-по-русски)

## Download

Get the latest release from the **Releases** page:

- `ScrapTune-portable.exe`: runs as is, nothing to install.
- `ScrapTune.exe`: much smaller, needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

Windows 10/11 x64. The program asks for administrator rights because Windows tweaks and CPU temperature sensors need them.

## Features

- **Rust tweaks**: turn off distracting effects, less camera shake, faster menus and more (writes `cfg/client.cfg`; Rust must be closed).
- **Graphics**: presets (Performance, Combat, Balance, Quality) and every `client.cfg` setting in a table.
- **Binds**: edit `keys.cfg`, a catalog of about 190 commands and ready-made binds (auto run, memory cleanup, auto craft…).
- **Windows optimization**: HAGS, Game Mode, page file, power plan, services, MPO and more. Each tweak shows its state, makes a backup first and can be rolled back.
- **Restore points**: one point saves game settings, binds, Steam launch options and Windows settings together.
- **Rust+**: alarms, smart switches, cupboard upkeep, storage monitors, cargo/heli/oil rig events, automations, team chat with a command bot (`!help`, `!pop`, `!craft`, `!timer`, `!spy`…), server map, 3D terrain map, vending machine search.
- **Statistics and tracking**: Steam profile, hours, bans, K/D and accuracy from Steam stats, a risk score, and session history collected by tracking players.
- **Tools**: night brightness, Twitch Drops auto collect, camera codes, server browser with wipe alerts.

### What you need to set up yourself

- **Steam Web API key** (Statistics, Tracking, Servers): free at <https://steamcommunity.com/dev/apikey>. Stored encrypted for your Windows user only.
- **Rust+ access**: in the Rust+ section press **Sign in with Steam**. No Node.js needed; the sign-in lasts 14 days, then press the button again. ScrapTune keeps the sign-in encrypted for your Windows user only.

All data stays on your PC: `%APPDATA%\ScrapTune` (settings, tracking, Rust+) and `%LOCALAPPDATA%\ScrapTune` (logs, cache).

## Build from source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Double-click `build.cmd`. Both versions appear in the `dist` folder.

Or by hand:

```bat
dotnet build ScrapTune\ScrapTune.csproj
dotnet publish ScrapTune\ScrapTune.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

### Translations

Every visible text is written in place as a pair: `Loc.T("русский", "English")` in C#, and `{l:T Ru='…', En='…'}` in XAML (see `ScrapTune/Loc.cs`).

### Debug-only test switches

`--ui-demo` (no tray or background jobs), `--lang=ru|en`, `--pages=<folder>` (renders every page to PNG on an empty data folder), `--live=<folder>`, `--stats=<SteamID>`, `--map3d=<file.map>`.

## License

[MIT](LICENSE). Third-party libraries: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

ScrapTune is not affiliated with or endorsed by Facepunch Studios. Use the Windows tweaks at your own risk; every tweak can be rolled back from the program.

---

## ScrapTune по-русски

Помощник для игры **Rust** под Windows: твики игры, пресеты графики, бинды, оптимизация Windows, Rust+ (сигнализации, устройства, бот командного чата, карта сервера, 3D-карта, торговые автоматы), слежка за игроками и статистика Steam.

Интерфейс на **русском** и **английском** (Настройки → Язык; по умолчанию как в Windows). Даты и время показываются так, как настроено в Windows.

### Скачать

Последняя версия на странице **Releases**:

- `ScrapTune-portable.exe` — запускается сразу, ничего ставить не нужно.
- `ScrapTune.exe` — намного меньше, нужен [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

Windows 10/11 x64. Программа просит права администратора: без них не работают твики Windows и датчики температуры процессора.

### Что настроить самому

- **Ключ Steam Web API** (Статистика, Слежка, Серверы): бесплатно на <https://steamcommunity.com/dev/apikey>. Хранится в зашифрованном виде только для вашей учётной записи Windows.
- **Доступ Rust+**: в разделе Rust+ нажмите **«Войти через Steam»**. Node.js не нужен; вход действует 14 дней, потом нажмите кнопку ещё раз. Вход хранится в зашифрованном виде только для вашей учётной записи Windows.

Все данные остаются на вашем ПК: `%APPDATA%\ScrapTune` и `%LOCALAPPDATA%\ScrapTune`.

### Собрать из исходников

1. Установите [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Запустите `build.cmd` двойным щелчком. Обе версии появятся в папке `dist`.

### Лицензия

[MIT](LICENSE). ScrapTune не связан с Facepunch Studios. Твики Windows вы применяете на свой риск; любой твик можно откатить из программы.
