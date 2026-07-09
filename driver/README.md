# Virtual Display Driver (Scaffolding)

## Goal

Register a virtual monitor with Windows 10/11 so the OS exposes an extra display surface that applications can move windows onto. The streaming server can then capture that display and send it to the tablet.

## Recommended Driver Model

Use an **Indirect Display Driver (IDD)** (UMDF-based) as per Microsoft’s WDK samples (sometimes referenced as the “Indirect Display” / “IddSampleDriver” approach).

This repo does not include Microsoft sample source code directly. Instead, it provides the expected integration approach and signing/installation constraints.

## Signing / “No Test Mode” Reality

Windows 10/11 will not load an unsigned display driver unless the machine is in Test Mode or the package is signed by Microsoft.

To meet the requirement “install without test-mode”, you need:
- Windows Driver Kit (WDK)
- An EV code signing certificate (to access Microsoft Hardware Program submissions)
- Submission of the built driver package for **Microsoft Attestation signing** (or full HLK signing)

After attestation, you receive a Microsoft-signed driver package that can be installed normally via a signed INF/CAT.

## Installation

Once you have a Microsoft-signed package, your installer can:
- stage the driver package (`pnputil /add-driver <inf> /install`)
- optionally create a companion Windows service for mode setting / health checks

## Integration With This Repo

After a virtual monitor exists:
- Set `monitorIndex` in `%ProgramData%\WebMonitor\config.json` to the virtual monitor’s index.
- Optionally set `targetWidth` / `targetHeight` to match the virtual display mode.

## Next Steps To Complete Driver Deliverable

1) Bring in the WDK IDD sample into `driver/VirtualDisplay/`
2) Customize EDID/mode list to match target tablet resolutions
3) Add an IOCTL or configuration channel (service → driver) for changing modes
4) Create an INF/CAT packaging layout
5) Submit for Microsoft Attestation signing

