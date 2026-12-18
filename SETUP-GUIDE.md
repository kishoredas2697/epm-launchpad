# EPM Launchpad: setup guide

EPM Launchpad is a small Windows app that sits in your tray. While you work in EPM in the browser, press **Ctrl+Alt+E** (or click the tray icon, or a browser bookmark). Excel comes up with a new sheet that is already connected through Smart View to the right pod, application and cube, with your starting grid and POV retrieved. There is no sign-in prompt.

## What you need

- Windows 10 or 11, 64-bit
- Microsoft Excel (Microsoft 365, 2019 or 2016, 32-bit or 64-bit)
- Oracle Smart View for Office, installed and working for your user
- An EPM Cloud account that can sign in with a **user name and password** (see "SSO accounts" below)

## 1. Install

**Option A: run the exe.** Copy `EpmLaunchpad.exe` to a folder of your choice, for example `%LOCALAPPDATA%\Programs\EPMLaunchpad`, and double-click it. It is self-contained, so you don't need to install .NET. The exe isn't code-signed, so the first time Windows SmartScreen may say "Windows protected your PC". Click **More info**, then **Run anyway**.

**Option B: installer.** If you have [Inno Setup 6](https://jrsoftware.org/isinfo.php), run `build.ps1 -Installer`. It creates `EPMLaunchpad-Setup.exe`, which installs per user (no admin rights needed) and adds Start menu and desktop shortcuts.

**Option C: build from source.** Install the .NET 8 SDK, then run `build.ps1` in this folder. The exe is written to `publish\`.

## 2. First run (about 3 minutes)

The app opens on the **Launch** page. The **Setup** card shows what is still missing.

1. **Install the Excel bridge.** Go to **Settings** and click **Install Excel bridge**. A hidden Excel opens for a few seconds and saves `EPMLaunchpad.xlam` to `%APPDATA%\EPMLaunchpad\bridge\`. Excel only lets a program add VBA when "Trust access to the VBA project object model" is on. The app switches that setting on for the few seconds the build takes, then puts it back the way it was.
2. **Add an environment.** Click **+ Environment** and fill in:
   - **Display name**, for example `Prod` or `Test`
   - **EPM URL**: paste any address from your EPM browser tab. The app keeps only `https://host`.
   - **User name** and **Password**: the password goes into Windows Credential Manager (Control Panel > Credential Manager > Windows Credentials, under `EPMLaunchpad/…`). It is never written to a file.
3. Click **Test connection and load apps**. The app reads your applications, cubes and dimensions through the Planning REST API and fills the Explorer tree.
4. Pick the **default application and cube**, then click **Save**. Alternatively, right-click a cube in the tree and choose **Set as quick launch default**.

Repeat step 2 for each pod (Dev, Test, Prod). The app detects which one you're in from the browser's address bar.

## 3. Daily use

| Do this | What happens |
|---|---|
| Press **Ctrl+Alt+E** anywhere | Launches for the pod in your current (or last-used) browser tab, using its default app, cube, template and POV |
| Left-click the tray icon | Same as the hotkey |
| Right-click the tray icon | Shows Recent launches and a list of every environment and cube |
| Click the **Ad hoc** browser bookmark on an EPM page | Launches for exactly that page's pod (see below) |
| Double-click a cube in the Explorer | Launches that cube |
| **Ctrl+Alt+Shift+E** | Opens the Launchpad window |
| Close the window | The app keeps running in the tray. To quit, use **Exit** on the tray menu. |

### Browser bookmark (recommended)

1. Go to **Settings > Browser bookmark** and click **Copy**.
2. In Edge or Chrome, add a bookmark to the favorites bar. Name it `Ad hoc` and paste the copied text as the URL.
3. Click it on any EPM page. The first time, the browser asks whether to open EPM Launchpad. Tick **Always allow** and click **Open**.

The bookmark passes the page address to the app, so detecting the pod always works, even when the address bar can't be read.

You can also build links by hand, for example for a desktop shortcut or a OneNote page:

```
epmlaunchpad://launch?env=Prod&app=Vision&cube=Plan1&template=P%26L%20by%20month&pov=FY25%20Actual
```

## 4. Templates and POVs (right panel)

**Templates** are starting grids. To make one:

1. Build the layout you want in a Smart View sheet.
2. Click **Capture sheet** in the toolbar. The app copies member names and leaves out the numbers.
3. Name the template and click **Save**.

You can also type a grid in the template editor: one line per row, with a Tab between cells, laid out like a Smart View free-form sheet.

**POVs** are lists of `Dimension#Member` lines, for example `Scenario#Actual`. After the first retrieve, the app applies them with `HypSetPOV` and retrieves again. Use the **Insert dimension** list to get the exact dimension names for your cube.

To make a template or POV part of the hotkey launch, pick it on the Launch page and click **Make these the defaults**.

## 5. Settings worth knowing

- **Detect the environment from the browser tab**: on by default. It reads the address bar of Edge, Chrome or Firefox.
- **Browser host match** (in the environment's Advanced section): add extra host patterns, such as `*-test.epm.*.oraclecloud.com`, if a pod has more than one URL.
- **Open each launch in a new workbook**: turn this off to add a sheet to the active workbook instead.
- **Warm start (experimental)**: when the app starts, it opens a hidden Excel that is already signed in to your default cube. Your first quick launch then appears instantly. This uses memory while it waits, and it is skipped if Excel is already open.
- **Start with Windows** and **Start in the tray**: turn these on so the hotkey is always ready.

## What happens when you launch

The app runs the same checks every time, in this order, and writes one summary line to the Output panel (for example `Excel: already open (pid 1234) · Sign-in: not needed`).

1. **Which Excel?** It uses an Excel that is already connected and waiting (warm start) if there is one. Otherwise it uses the Excel it launched into last, then any Excel you already have open, and only then starts a new one.
2. **Is Excel ready?** It makes sure Smart View and the bridge add-in are loaded. If Excel is busy, for example a cell is being edited or a dialog is open, the app says so after a few seconds instead of hanging.
3. **Is a sign-in needed?** The app remembers which Excel windows are already signed in to which pod. If this one is, it connects straight away.
4. **Sign-in.** If Smart View opens Oracle's sign-in page (the "Login" window inside Excel), the app fills in your saved user name and password and clicks **Sign In**. It only does this for that Excel's own windows, and only for pages on `oraclecloud.com`.
5. **Recovery.** If Smart View fails hard inside an Excel that is already in use, the app marks that Excel and retries once in a fresh Excel window. Later launches skip the marked Excel.

If you close an Excel window that the app was using, the app lets go of it within about 20 seconds, so no hidden Excel is left running.

The Smart View steps are also written to the Output panel (lines starting with `Bridge:`) and to `%APPDATA%\EPMLaunchpad\logs\bridge.log`.

## SSO accounts

The silent sign-in and the REST API both use Basic Auth. If your identity domain forces every user through a corporate SSO page, a silent sign-in with a password isn't possible. In that case:

- Ask your EPM admin whether your user can be enabled for direct identity domain sign-in. Oracle's EPM Automate and REST API need this too, so it's a common request. Or use a service account that isn't federated, for read-only analysis.
- If your account can't use basic sign-in, the app still opens Excel, adds the sheet and calls Smart View, but Smart View shows its own browser sign-in once per Excel session.

## Troubleshooting

All activity is written to the **Output** panel and to `%APPDATA%\EPMLaunchpad\logs\`.

| Message | Fix |
|---|---|
| Oracle's sign-in page stays open and isn't filled in | Re-enter the password in the environment and click Save. Check that the user name is exactly what you type on Oracle's page. If your account is SSO-only, see above. |
| `Smart View connect failed (-...)` | Check the URL, user name and saved password. If the Smart View panel shows a server name for this pod that isn't the host name, enter it under **Advanced > Smart View server name**. |
| `File not found: HsAddin` or `Run-time error 53` | Smart View isn't loaded in that Excel. In Excel, go to File > Options > Add-ins > COM Add-ins and tick Oracle Smart View for Office. Or add the Smart View `bin` folder (for example `C:\Oracle\SmartView\bin`) to your user PATH. |
| `Excel did not allow the bridge to be added` | Your IT policy blocks "Trust access to the VBA project object model". Use the manual install below. |
| Hotkey "already used by another app" | Choose another key in **Settings > Hotkeys**, for example `Ctrl+Alt+F12`. |
| The pod isn't detected | Use the browser bookmark, or set **Browser host match** for that environment. |
| Retrieve fails with a template | Template member names must exist in that cube. Launch once with "Smart View default grid" to confirm the connection works. |

### Manual bridge install (when IT blocks VBA project access)

1. Go to **Settings** and click **Export VBA module**. This saves `EPMLaunchpadBridge.bas` to Documents.
2. In Excel, open a new workbook. Press Alt+F11, choose File > Import File, and pick the `.bas` file.
3. Save the workbook as an **Excel Add-in (\*.xlam)** named `EPMLaunchpad.xlam` in `%APPDATA%\EPMLaunchpad\bridge\`. Repeat this after each app update that changes the bridge.
4. Restart EPM Launchpad. The Setup card should now show the bridge as ready.

## Where things are stored

| What | Where |
|---|---|
| Environments, templates, POVs, hotkeys | `%APPDATA%\EPMLaunchpad\settings.json` (no passwords) |
| Passwords | Windows Credential Manager, entries named `EPMLaunchpad/<id>` |
| Excel bridge | `%APPDATA%\EPMLaunchpad\bridge\EPMLaunchpad_v1_4_0.xlam` (rebuilt automatically when the app updates) |
| Logs | `%APPDATA%\EPMLaunchpad\logs\` |
| Registry (current user only) | `HKCU\Software\Classes\epmlaunchpad` (bookmark links) and, if enabled, `HKCU\...\Run\EPMLaunchpad` |

To uninstall, quit the app from the tray, delete the exe and `%APPDATA%\EPMLaunchpad`, and remove the `EPMLaunchpad/…` entries from Credential Manager.

## How it works (for the curious)

- **WPF app (.NET 8).** The tray icon, global hotkeys and UI Automation (which reads the browser's address bar) all run here.
- **Excel through late-bound COM.** The app attaches to the running Excel, or starts one, and makes sure the Smart View COM add-in is connected.
- **The bridge add-in** declares Smart View's VBA API and exposes `LP_Launch`, which connects with `HypConnect` through a named private connection (created with `HypCreateConnectionEx`), falling back to a `URL|server|app|cube` connection string, lays down the template, runs `HypRetrieve`, then `HypSetPOV` and `HypRetrieve` again.
- **The password** is read from Credential Manager right before each launch and passed to Excel in memory.
