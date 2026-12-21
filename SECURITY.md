# Execution boundary

## Desktop control

Windows Desktop and macOS Desktop can inspect the selected window and send real input. Start in an isolated test environment with disposable data. Review the actual target and text before acting. Avoid credentials, sensitive information, permission changes, payments, deletion and messaging. A confirmed input can reach the wrong control. On Windows a direct app or folder request may launch immediately on submission.

Use Esc in the command bar to cancel pending work. Return via the taskbar on Windows or the Dock on macOS. Already dispatched actions can still take effect. Dictation produces a draft. The model can miss a negation or a correction. Do not depend on a spoken stop command.

The macOS Desktop app has no App Sandbox entitlement. It uses screen recording permission for window capture and Accessibility for input and editor checks. Its command bar listens for Esc locally and requests a temporary Esc hotkey during a confirmed handoff. The Windows ZIP is unsigned and the Mac build uses an ad hoc signature. Keep operating system safeguards enabled.

## Standalone prediction

The standalone model and image CLI read supplied pixels and return predictions. They do not send OS input. End a CLI run with Ctrl-C.

Treat logs, imported images and speech as sensitive. Share only redacted synthetic reproductions. If reporting an isolation defect, contact the maintainer privately before disclosing reproduction details. Do not attach real screenshots, personal information, audio or credentials.
