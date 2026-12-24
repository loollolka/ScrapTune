# Third-party notices

ScrapTune is MIT-licensed. It uses these libraries (downloaded from NuGet at build time, bundled into the release .exe):

| Library | License | Project |
|---|---|---|
| CommunityToolkit.Mvvm | MIT | https://github.com/CommunityToolkit/dotnet |
| K4os.Compression.LZ4 | MIT | https://github.com/MiloszKrajewski/K4os.Compression.LZ4 |
| LibreHardwareMonitorLib | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| Microsoft.Web.WebView2 | BSD-3-Clause (Microsoft) | https://aka.ms/webview |
| RustPlusApi, RustPlusApi.Fcm, RustPlusApi.Fcm.Registration | MIT | https://github.com/HandyS11/RustPlusApi |
| System.Management | MIT | https://dot.net/ |

LibreHardwareMonitorLib is used unmodified; its source code is available at the project link above (MPL-2.0).

At runtime ScrapTune downloads item and decay data (JSON files) from the
[rustplusplus](https://github.com/alexemanuelol/rustplusplus) project. Those files are not part of this repository.

Getting the Rust+ access file uses [rustplus.js](https://github.com/liamcottle/rustplus.js), run by the user with `npx`.

ScrapTune is not affiliated with or endorsed by Facepunch Studios. "Rust" and "Rust+" are trademarks of Facepunch Studios.
