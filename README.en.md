<img src="docs/icon.png" width="76" alt="TapIsle">

# TapIsle

[Latest release](https://github.com/Sandy2157/TapIsle/releases/latest) · [简体中文](README.md) · [Build guide](PUBLISH.md)

Create a Windows shortcut that opens your meeting notes, moves the window to the left and opens your calendar. Run it from the keyboard or tap it on your phone. Windows works on its own. A phone connects over your local network without an account.

![Windows shortcuts and app labels](docs/quick.png)

> **Android migration from KeyDeck 1.0.1** — TapIsle 1.0.2 uses a different signing certificate. Record any custom mobile shortcuts and settings before uninstalling the old app. Uninstalling erases local app data. Install the new APK and pair again. Windows and web users can skip this step.

## Get started

1. On Windows 10 or 11 with .NET Framework 4.8, use the installer or extract the portable ZIP and run `TapIsle.exe`. Older releases may be labeled KeyDeck.
2. Under **Shortcuts**, create a shortcut called Screen capture. Assign `Ctrl + Alt + 4` and add a key combination action for `Win + Shift + S`. Save and try it.
3. Connect both devices to a trusted LAN and open **Devices** on the PC. With Android 8 or newer, install the APK and scan the App QR code inside TapIsle. On iOS, HarmonyOS or another mobile browser, scan the web QR code and enter the pairing code.
4. Tap the shortcut on the phone. Use Text or Files to transfer content. Check which devices are connected before sending anything.

| Android app | Mobile browser |
| :---: | :---: |
| <img src="docs/android.png" width="320" alt="Android layout illustration"> | <img src="docs/mobile-web.png" width="320" alt="Mobile browser running TapIsle"> |

The desktop and browser screenshots use example data. The Android image illustrates the app layout. All three clients support English, Chinese and the system default.

## Everyday controls

- Turn a group off to pause its shortcuts. Individual switches keep their settings. The independent guard defaults to `Win + Esc` and disables the other shortcuts.
- `Ctrl + K` searches while the main window has focus. Drag actions or select one and press `Alt + Up / Down` to reorder. Test runs execute real actions.
- Add app targets on the PC before launching them from a phone. For local files or folders, create a shortcut on the PC.
- Check for updates in About on Windows or Settings on Android. The web client ships with Windows. Refresh the page after a desktop update.

**LAN traffic is unencrypted.** Keep pairing enabled and only use trusted networks and devices. Authorized peers can send keystrokes, run configured actions and access clipboard content. Never expose the service to the internet.

[Security and private reporting](SECURITY.md) · [Protocol](protocol.md) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [MIT](LICENSE)
