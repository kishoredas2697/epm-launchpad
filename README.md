# EPM Launchpad

One-click Smart View ad hoc analysis for Oracle EPM Cloud.

While you work in EPM in the browser, press **Ctrl+Alt+E** (or click the tray icon, or a browser bookmark). Excel opens a new sheet that's already connected through Smart View to the right pod, application and cube, with your starting grid and POV retrieved. If Oracle's sign-in page appears, the app fills in your saved credentials for you.

- Dark, IDE-style window: environment, app, cube and dimension explorer, workspace tabs, saved POVs and templates, and an output log
- Several environments (Dev, Test, Prod), detected from the browser tab's address
- Passwords kept in Windows Credential Manager, never in files
- **No admin rights and no installation.** One self-contained exe that writes only to `%APPDATA%` and `HKCU`

## Download

Get `EpmLaunchpad-win-x64.zip` from [Releases](../../releases). Unzip it anywhere and run `EpmLaunchpad.exe`.

The exe isn't code-signed. The first time you run it, Windows SmartScreen may show a warning: click **More info**, then **Run anyway**.

## Requirements

- Windows 10 or 11 (64-bit)
- Excel (Microsoft 365, 2019 or 2016)
- Oracle Smart View for Office

See [SETUP-GUIDE.md](SETUP-GUIDE.md) for first-run steps, how sign-in works, and troubleshooting.

## Build from source

Install the .NET 8 SDK, then run `.\build.ps1`. The exe is written to `publish\`. The Release workflow builds the same exe on GitHub when you push a `v*` tag, or when you run it from the Actions tab.

## License

MIT
