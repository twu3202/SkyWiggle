SkyWiggle Desktop    /    macOS · Apple silicon
简体中文使用说明见 ReadMe.zh-Hans.txt。

Start on an isolated test desktop. This app can send real clicks, scrolls and keyboard input. Avoid payments, sending messages, deleting data, sensitive fields and permission dialogs. You cannot rely on undo after dispatch.

Open SkyWiggle Desktop.app for the command bar. English is the default. Type supported English or Chinese commands directly. You don’t need to switch languages.

Press Return to preview. Confirm with the separate button. Esc in the bar cancels pending work and hides it. Use the Dock icon to show it again. Quit with ⌘Q. During handoff Esc and manual input can interrupt a pending action.

Start with typed commands
    Open browser
    Open Finder then open Downloads
    Open Home
Check the application or folder before confirming. Only existing, accessible local directories are supported. Browsers may restore old tabs.

Control a window
    The first window selection may request Screen Recording. The first input confirmation may request Accessibility. After granting access, preview again. You may need to restart the app. Neither permission is needed just to open apps or folders.
    Press ⌘L and select a visible window. Try Scroll down, Click 6, Click “Help” or Pick.
    Inspect the marker. Click in the preview to adjust its location before confirming. If SkyWiggle can’t find a reliable target, pick one manually.
    For Type “Hello”, first confirm a click in a supported multiline editor. Check the caret and confirm typing in the same window within 30 seconds. Single-line fields, passwords, selections, unsupported controls and text longer than 20 UTF-16 units are refused.
    Previews expire after 30 seconds. If the window, view or focus changes, preview again. Check the actual result after dispatch.

Optional dictation
    Requires macOS 26+, microphone access and an installed language pack. Dictation uses the first English or Chinese language in macOS preferences, defaulting to US English. Install that language’s offline speech assets before using the mic. Click the mic and wait for Listening before speaking. If prompted for access, grant it and try again.
    After about 700 ms of quiet, press Return to finish or wait for about 1.6 seconds of quiet. Check the transcript, especially names, digits and negatives, then submit separately. Edit a locked draft or dictate again. Use Esc to stop.
    Short spoken digits can be misheard. Use the keyboard for precise targets.

Local ad hoc signature. No Apple notarization. Requires macOS 14+ on Apple silicon. Window capture, permissions, live microphone and real input delivery have yet to be verified on an interactive Mac. Screens are read on demand. The app uses local OCR for labels and checks system focus metadata for text entry. Actions require review.
