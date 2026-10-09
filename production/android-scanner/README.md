# Ticketbox Scanner APK

Small Android WebView shell for the existing `/scanner` page. It opens the site over HTTPS so the scanner uses the site's same-origin session cookie and CSRF flow. For local development, it accepts HTTP navigation only on the configured `localhost` or `127.0.0.1` host; camera access remains limited to the configured scanner origin. Configure the Ticketbox host on first launch; the app remembers it on that device.

The camera scanner runs in the site page. The Android shell grants camera access only to the configured host. QR contents stay in page memory and check-in still requires a live server response.

## Build on Windows

Requirements: JDK 17, Android SDK Platform 36, and Build Tools 36.0.0.

```powershell
.\gradlew.bat assembleDebug
```

APK output: `app/build/outputs/apk/debug/app-debug.apk`.

Install on a connected Android device with `adb install -r app/build/outputs/apk/debug/app-debug.apk`.

The debug APK is suitable for internal installation. The staff account must already have a show-and-gate assignment.

## Run against local Docker Compose

Start the local stack from the repository root:

```powershell
docker compose -f production/docker-compose.yml up -d --build
adb reverse tcp:3000 tcp:3000
adb reverse tcp:5000 tcp:5000
```

Connect the phone over USB with USB debugging enabled (or use an Android emulator), install the APK, then enter `http://localhost:3000` in the app. The first reverse mapping exposes the frontend; the second exposes the local OIDC issuer on the backend port. Keep both mappings active while signing in and using the scanner. If `BACKEND_HOST_PORT` is customized, use that port in the second command.

For a deployed environment, enter its HTTPS host instead. The local HTTP exception requires Android 7.0 (API 24) or newer; HTTPS remains available on the app's full supported Android range.
