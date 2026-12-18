# Meridian

A modern Excel add-in for Oracle EPM Cloud. It reads data straight from the Planning REST API (`exportdataslice`) into the sheet, with a docked task pane (dark and light), a searchable member picker, POV chips and a coloured environment badge (Prod is red). Built for learning and research. Not affiliated with Oracle.

**v1 is read-only.** Not yet: ad hoc drill and pivot, write-back (`importdataslice`), grid-size limits beyond a 2M cell cap, OAuth for SSO-only pods.

## Get the add-in (no build needed)

1. On GitHub open **Actions > Meridian add-in**, pick the latest run, and download the **Meridian-addin** artifact. Unzip it.
2. Use `Meridian64.xll` for 64-bit Excel (the usual one). Use `Meridian32.xll` for 32-bit.

## Or build it yourself (Windows, no admin)

Double-click `build-meridian.cmd` in the repo root. If the .NET SDK is missing it installs one for your user only. The files appear in `dist\`.

## Load it in Excel (no admin)

1. Right-click the `.xll`, open **Properties**, and tick **Unblock** if it is shown. Better still, keep the file in a folder you have marked trusted (see below).
2. In Excel: **File > Options > Add-ins > Manage: Excel Add-ins > Go > Browse**, pick the `.xll`, then OK. It loads for your user and reloads each time Excel starts.
3. A **Meridian** tab appears. Click **Open Meridian**.
4. In the pane click the gear, add your pod (`https://<pod host>`), user name and password, and Save. Passwords go to Windows Credential Manager. **Import from EPM Launchpad** copies the environments you already saved there.
5. Pick application and cube. For each dimension choose **Rows**, **Cols** or **POV** and add members (search by name or alias; expand with Children, Descendants, Level 0 and so on). Click **Refresh data**.

If Excel blocks the add-in, add its folder under **File > Options > Trust Center > Trust Center Settings > Trusted Locations** (this is per user and needs no admin).

## Notes

- Targets .NET Framework 4.8 (already on Windows 10 and 11) and Excel-DNA 1.8. The `.xll` is self-contained.
- Sign-in is Basic Auth over HTTPS, the same as the Launchpad's REST calls. Pods that only accept SSO will answer 401.
- The member list comes from the Planning "Get dimension details" endpoint and is read leniently. If a pod returns a shape the picker cannot read, the list will look incomplete; please report the response so the parser can be fixed. This part has not been tested against a live pod yet.
- Settings live in `%APPDATA%\Meridian\settings.json` (no passwords).
