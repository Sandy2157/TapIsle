<img src="docs/icon.png" width="76" alt="TapIsle">

# TapIsle

[Latest release](https://github.com/Sandy2157/TapIsle/releases/latest) · [简体中文](README.md) · [Build guide](PUBLISH.md)

Create a Windows shortcut that opens your meeting notes, moves the window to the left and opens your calendar. Run it from the keyboard or tap it on your phone. Windows works on its own. A phone connects over your local network without an account.

![Windows shortcuts alongside smart rules and apps](docs/quick-en.png)

> **Android migration from KeyDeck 1.0.1** — TapIsle 1.0.2 uses a different signing certificate. Record any custom mobile shortcuts and settings before uninstalling the old app. Uninstalling erases local app data. Install the new APK and pair again. Windows and web users can skip this step.

## Get started

1. On Windows 10 or 11 with .NET Framework 4.8, use the installer or extract the portable ZIP and run `TapIsle.exe`. Older releases may be labeled KeyDeck.
2. Under **Shortcuts**, create a shortcut called Screen capture. Assign `Ctrl + Alt + 4` and add a key combination action for `Win + Shift + S`. Save and try it.
3. Connect both devices to a trusted LAN and open **Devices** on the PC. With Android 8 or newer, install the APK and scan the App QR code inside TapIsle. On iOS, HarmonyOS or another mobile browser, scan the web QR code and enter the pairing code.
4. Tap the shortcut on the phone. Use Text or Files to transfer content. Check which devices are connected before sending anything.

| Android · Air mouse | Android · Touchpad and joystick | Mobile web · Shortcuts |
| :---: | :---: | :---: |
| <img src="docs/android-air.png" width="270" alt="Air mouse buttons and scroll wheel"> | <img src="docs/android.png" width="270" alt="Virtual joystick over the touchpad"> | <img src="docs/mobile-web.png" width="270" alt="Windows shortcuts in a mobile browser"> |
| Tilt to move the pointer. Drag the wheel to scroll. | Drag to move. Hold and drag to scroll. | Scan the QR code and tap a shortcut. |

Windows screenshots use a temporary demo configuration. Both Android views were captured from a mirrored phone. The browser image comes from the earlier demo. All three clients support English, Chinese and the system default.

## Tools · Android Beta

Update both apps, enable pairing on the PC and connect over a trusted LAN. Review saved devices first. Open **Tools** between Keys and Text. Tap a corner to expand or collapse a mode. Tap the heading for gestures.

- **Air mouse** opens by default on devices with a gyroscope. Devices without one start on the touchpad. Rotate the phone to point and tap either side to click. Double-tap the left side to open a file. To drag, tap the left side, press again for about 0.2 seconds and turn your phone. Push the ball in the lower circle and hold to scroll. Push farther for faster scrolling. Hold the center to reposition your hand.
- **Touchpad** works without a gyroscope. Move or tap with one finger. Tap twice to double-click, or keep the second tap down and move to drag. Scroll or right-click with two fingers. Tap with three for middle-click.
- **Joystick** opens over the touchpad. Push the knob to move the pointer. Use the center for small adjustments and the edge for full speed. Tap the knob to click, or tap and hold again to drag. Hold the knob directly for 0.35 seconds until vibration or a color change, then push to scroll in four directions. Release to exit. The area outside the circle stays active. The joystick uses touchpad sensitivity and needs no gyroscope.
- **Side buttons** send Alt+Right for Forward on the left and Alt+Left for Back on the right. Hold either button to edit its label and shortcut. Swipe across the key rows for more choices. Both pointer modes share these buttons.

Each mode remembers its own pointer speed (25%–300%). Center returns the pointer to the middle of its current monitor. Fine scrolling and centering require Windows pointer Beta 2. Horizontal scrolling depends on the receiving app.

Windows adjusts smoothing to the sample rate and network jitter. If lifting a tablet moves the pointer down, select **Invert vertical movement** in the air mouse speed controls. Android 10 and later request low-latency Wi-Fi while the connected control panel is active, which may increase power use. Switching tabs or leaving the app stops control and releases this request. Bluetooth does not support pointer input. Tap the question mark in Tools for a gesture guide. Enhanced glass is optional in Android settings.

## Mobile web

Scan the web QR code and enter the PC pairing code. The Tools tab supports pointer movement, tap, double tap, tap then hold to drag, two-finger scrolling and right-click, three-finger middle-click, speed adjustment and centering. Filter shortcuts by group or queue multiple files for upload. Air mouse and joystick remain Android-only.

The web touchpad requires pairing to stay enabled and a session verified with the pairing code. Reconnect with the code if the earlier session skipped verification. Use only trusted networks.

## Windows preferences

Hold a sidebar button and slide vertically. Release to switch tabs or release outside the sidebar to cancel.

Switches save immediately after any required confirmation. Press Enter or leave a port or folder field to save. Changing the port restarts the service. New profiles log to `%APPDATA%\TapIsle\tapisle.log`. Existing profiles may retain the DeskLink folder.

In Settings, select **Enhanced glass · Mist jade**, then confirm to apply it immediately. The mint selection slides between tabs, highlights follow the pointer and switches spring into place. These effects cost more during repaints. The animation timer stops when idle. Clear the option to restore the default theme.

## Smart rules · Windows Beta

In **Shortcuts → New rule**, choose an event, optional conditions and an ordered set of actions. For a quick test, select **App gains focus**, enter `notepad.exe` and add a PC notification. Save and switch to Notepad. **Check conditions** evaluates current state without running actions.

![Rule editor with an app trigger, power and time conditions, and two actions](docs/rules-en.png)

Match all or any conditions. Time ranges include both ends. Entries such as `9:00` and `900` become `09:00` when you leave the field. An earlier end time is marked “(next day)”.

Focus rules wait about 220 ms for the foreground window to settle and ignore common tray menus and system notifications. Processes match by executable name. Start and exit events use one shared scan every three seconds and may miss short-lived processes. Scheduled events use local time with no catch-up after the scheduled minute. Rules run in the Windows GUI, including the tray, while the headless executable does not run them.

Pause keeps each rule's switch. The loop guard pauses rules, cancels pending steps and disables other shortcuts. It cannot undo completed actions or stop external processes already started. Back up `settings.json` before reverting to older builds.

## Everyday controls

- Turn a group off to pause its shortcuts. Individual switches keep their settings. The independent guard defaults to `Win + Esc` and disables the other shortcuts.
- `Ctrl + K` searches while the main window has focus. Drag actions or select one and press `Alt + Up / Down` to reorder. Test runs execute real actions.
- Add app targets on the PC before launching them from a phone. For local files or folders, create a shortcut on the PC.
- Check for updates in About on Windows or Settings on Android. When GitHub limits API requests, version checks use the official release page. Open that page to download updates. The web client ships with Windows. Refresh the page after a desktop update.

**LAN traffic is unencrypted.** Keep pairing enabled and only use trusted networks and devices. Authorized peers can send keystrokes, run configured actions and access clipboard content. Never expose the service to the internet.

[Security and private reporting](SECURITY.md) · [Protocol](protocol.md) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [MIT](LICENSE)
