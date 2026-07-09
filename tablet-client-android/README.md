# WebMonitor Tablet Apps

This folder now contains two native Android clients:
- `app`: legacy build for Android 4.4 / API 19 and up
- `appModern`: separate build for Android 9 / API 28 and up

Both apps:
- Receives the video stream via WebSocket as raw JPEG frames (`/ws/frames/raw`)
- Draws frames to a `SurfaceView` (drops frames automatically by only rendering the newest)
- Forwards touch to Windows via WebSocket (`/ws/input`)

## Prereqs

- Android Studio
- Android SDK Platform 34 (used for compileSdk)

## Build APK

Open `tablet-client-android/` in Android Studio and choose the module you want to build:
- `app` for older tablets like Android 4.4 / KitKat
- `appModern` for newer tablets running Android 9+

Current targets:
- `app`: `minSdkVersion 19`, `targetSdkVersion 34`
- `appModern`: `minSdkVersion 28`, `targetSdkVersion 34`

Debug APK outputs:
- `app/build/outputs/apk/debug/app-debug.apk`
- `appModern/build/outputs/apk/debug/appModern-debug.apk`

## Use

1) Run the Windows server.
2) On the tablet, open the app and enter: `PC_IP:PORT` (example `192.168.1.10:8080`)
3) Tap **Connect**

If mDNS is working on your Wi‑Fi, the app will also try to discover the server automatically and populate the field.

Once connected:
- The top overlay auto-hides for true fullscreen
- Tap the status text to toggle the overlay
- Long-press the status text to toggle HQ decode (clearer but may be slower)

## Smoothness Tips

On the Windows PC (config / GUI):
- For Samsung Galaxy Tab SM-T230NU (WXGA 1280x800), try:
  - Best quality: `targetWidth=1280`, `targetHeight=800`
  - Smoother: `targetWidth=1024`, `targetHeight=640`
- Try `jpegQuality` 40–60
- Try `targetFps` 20–30

On the network:
- Use the same Wi‑Fi AP; avoid congested channels

## Android 9+ note

The `appModern` build explicitly allows local-network cleartext `http://` and `ws://`
traffic so it can connect directly to the WebMonitor server on your LAN without
requiring HTTPS.
