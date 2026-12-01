# Windows Notch v3.4.1 (Windows x64)

## Bug Fix
- **Removed blank gray box behind the floating pill on Windows 11**: Removed `DWMWA_SYSTEMBACKDROP_TYPE` / `DWMWA_WINDOW_CORNER_PREFERENCE` from the `AllowsTransparency="True"` layered WPF `MainWindow` so only the dark smoked-glass Dynamic Island pill floats cleanly over your desktop with 100% transparent click-through surroundings.
- **Tight Dynamic Window Bounds**: `MainWindow` now dynamically resizes tightly around the collapsed pill (`500×110`), peek pill, expanded 9-tab panel, speech bubbles, and liquid droplet banners so it never obstructs normal desktop work.

## Quick Start
1. Download **`WindowsNotch-v3.4.1-win-x64.zip`**.
2. Extract and double-click **`WindowsNotch.exe`**.
