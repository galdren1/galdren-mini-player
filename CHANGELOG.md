# Changelog

## 1.1.0

- Redesigned the playback window and taskbar controls around the cover, track information and timeline.
- Made the taskbar timeline seek immediately on click and preview a new position while dragging.
- Reduced taskbar layout checks, reused decoded cover art, and scaled back idle media refreshes.
- Reduced the memory footprint of the bundled desktop runtime.

## 1.0.1

- Fixed click and drag seeking in the main window so the requested position is sent to the active media session.
- Kept a seek valid when the source changes its seekable range during the gesture.

## 1.0.0

- Turned the workstation media panel into a movable, resizable Windows 11 controller that follows the current system media session.
- Added track metadata, artwork, timeline, playback commands, optional global shortcuts, compact mode and always-on-top.
- Added a taskbar strip with artwork, playback controls and progress. When installed together, it makes room for Bluetooth Battery.
- Added a tray icon, optional sign-in startup, English and Russian, system/light/dark appearance, and manual release checks.
- Added per-user MSI setup, SHA-256 files, automated builds and installation checks.
