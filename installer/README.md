# Installer Notes

This repo builds a Windows installer with Inno Setup.

## What It Installs

- `WebMonitor.Server.exe`
- `WebMonitor.Gui.exe`
- Default config at `%ProgramData%\WebMonitor\config.json`

The bundled default config now starts in automatic client-native resolution mode:
- `useClientNativeResolution = true`
- `targetWidth = null`
- `targetHeight = null`

That means a connected tablet/app can drive the stream resolution automatically by default.

## Build The Installer

1. Install Inno Setup 6
2. From the repo root, run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
```

If `ISCC.exe` is not in the normal install location, pass it explicitly:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 -IsccPath "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
```

Output:

```text
dist\Installer\WebMonitorSetup.exe
```

## Notes

- The installer copies the published app from `dist\WebMonitor\`
- If that folder is missing, `build-installer.ps1` runs `publish.ps1` first
- The installer adds a Windows Firewall rule for TCP port `8080`
- Users can later change the port in the GUI, but the firewall rule created by the installer is only for the default port

## Driver Installation

Virtual display drivers are still separate from this installer.

For driver packages, the normal flow is:

```powershell
pnputil /add-driver <path-to-inf> /install
```

Display drivers must still be properly signed for normal Windows 10/11 installation without Test Mode.
