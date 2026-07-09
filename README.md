# WebMonitor

Windows desktop components that capture a selected display in real time and stream it over a local HTTP server so an older Android tablet can act as a wireless second screen in a browser.

The repo also includes a native cross-platform desktop receiver built with Avalonia so Windows and Linux machines can connect to the same server and act as low-latency second-screen clients.

This repository contains:
- A Windows-only capture + JPEG encode pipeline
- An ASP.NET Core HTTP server with MJPEG and WebSocket frame streaming
- An HTML5 client that works on Android 4.4-era browsers (MJPEG mode)
- Native Android clients for legacy and modern devices
- A native Avalonia desktop client for Windows and Linux receivers
- Touch-to-Windows input forwarding (touch events → WebSocket → mouse injection)
- A configuration GUI
- Driver/installer scaffolding and a realistic signing path for a virtual display adapter

## Quick Start (dev)

1) Build

```powershell
dotnet build .\WebMonitor.sln -c Release
```

2) Run the server (default port 8080)

```powershell
dotnet run --project .\src\WebMonitor.Server\WebMonitor.Server.csproj
```

3) On the tablet, open:
- `http://<PC-IP>:8080/` (MJPEG mode, Android 4.4 compatible)
- Optional: `http://<PC-IP>:8080/?mode=ws` (WebSocket frames; may not work on the stock Android 4.4 browser)
- Native app (smoothest): build and install the Android client in [tablet-client-android](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/tablet-client-android) and connect to `PC_IP:PORT`
- Native desktop app: run [WebMonitor.DesktopClient](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.DesktopClient) and connect to `PC_IP:PORT`

## Desktop Client

Use the desktop client when you want another Windows or Linux machine to behave like a smooth receiver instead of using a browser.

Features:
- Raw JPEG frame streaming over `/ws/frames/raw`
- Latest-frame-wins decoding to keep latency low under load
- Fit / Fill scaling, zoom, fullscreen, and tablet vs mouse input modes
- Text input via `/api/input/text-plain` and special keys via `/api/input/key`
- Dynamic `/api/target` size updates so the server can match the receiver window size

Run from source:

```powershell
dotnet run --project .\src\WebMonitor.DesktopClient\WebMonitor.DesktopClient.csproj
```

Publish standalone desktop client builds:

```powershell
.\publish-desktop-client.ps1
```

Optional single-runtime publish examples:

```powershell
.\publish-desktop-client.ps1 -Rid win-x64
.\publish-desktop-client.ps1 -Rid linux-x64
```

Output folders:

- `.\dist\DesktopClient\win-x64\`
- `.\dist\DesktopClient\linux-x64\`

Usage:
- Start `WebMonitor.Server` on the Windows capture machine
- Launch the desktop client on the receiver machine
- Enter `HOST:PORT`, click `Connect`, then use `Fullscreen`, `Scale`, `Zoom`, and `Mode`

## Installable EXE (no .NET required)

To produce standalone EXEs (self-contained, single-file) for end users:

```powershell
.\publish.ps1
```

Output folder:

`.\dist\WebMonitor\`

Run:
- `WebMonitor.Gui.exe` to configure `%ProgramData%\WebMonitor\config.json` and start/stop the server
- `WebMonitor.Server.exe` to run the server directly (uses the same config file)
- `WebMonitor.DesktopClient.exe` to use another Windows machine as a native receiver client

## Setup EXE (installer)

This creates a single `WebMonitorSetup.exe` that installs to Program Files and creates shortcuts for the GUI and desktop client.

Prereq: install Inno Setup 6.

```powershell
.\build-installer.ps1
```

Output:

`.\dist\Installer\WebMonitorSetup.exe`

## Components

- Server: [WebMonitor.Server](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.Server)
  - `/` static client
  - `/mjpeg` MJPEG stream (`multipart/x-mixed-replace`)
  - `/ws/frames` WebSocket binary JPEG frames
  - `/ws/frames/raw` WebSocket binary raw JPEG frames (for the native Android app)
  - `/ws/input` WebSocket text JSON touch events
  - `/ws/input/raw` WebSocket binary touch events (lower overhead; used by the Android app)
  - `/api/screens` list of detected monitors (index/device/bounds) to help pick `monitorIndex`
  - `/api/info` convenience endpoint for IP/port display
- Capture: [WebMonitor.Capture](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.Capture)
  - GDI capture of a selected monitor
  - JPEG encoder
  - Latest-frame hub for fan-out
- Input: [WebMonitor.Input](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.Input)
  - Touch → mouse injection using `SendInput`
- GUI: [WebMonitor.Gui](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.Gui)
  - Edits the shared config file and can launch the server executable
- Desktop Client: [WebMonitor.DesktopClient](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/src/WebMonitor.DesktopClient)
  - Cross-platform Windows/Linux receiver built with Avalonia
  - Uses `/api/info`, `/api/target`, `/ws/frames/raw`, `/ws/input/raw`, `/api/input/text-plain`, and `/api/input/key`

## Configuration

The config file is stored at:

`%ProgramData%\WebMonitor\config.json`

Key fields:
- `port`: HTTP port (default 8080)
- `targetFps`: capture loop target FPS (default 30)
- `jpegQuality`: 1–100
- `monitorIndex`: which Windows display to capture
- `targetWidth` / `targetHeight`: optional downscale
- `enableMdns`: enables mDNS announcements on the LAN
- `enableInput`: enables touch input forwarding

## Firewall

You must allow inbound TCP to the configured port on your Windows firewall for the tablet to connect.

Example:

```powershell
netsh advfirewall firewall add rule name="WebMonitor" dir=in action=allow protocol=TCP localport=8080
```

## Browser Compatibility (Android 4.4.2 stock browser)

Android 4.4-era stock browsers typically do not support modern WebRTC. This project defaults to MJPEG because:
- It works with `<img>` on very old browsers
- It does not require MediaSource Extensions or WebRTC

Latency and frame-rate depend on:
- Wi‑Fi quality and congestion
- resolution chosen (`targetWidth`/`targetHeight`)
- JPEG quality

## Virtual Display Driver (Windows 10/11)

Creating a true “virtual monitor” requires a Windows display driver (typically an Indirect Display Driver, IDD).

Important constraints:
- Installing a driver on Windows 10/11 without Test Mode requires the driver package to be signed by Microsoft.
- Practically, that means using the WDK and submitting the driver to Microsoft for Attestation or HLK signing using an EV code signing certificate.

Scaffolding and guidance is in [driver/README.md](file:///c:/Users/Wkzdy/Documents/trae_projects/web-monitor/driver/README.md).
