# <img src="assets/animation-zones.png" width="48" align="middle" alt=""> Animation Zones

Official home of **Animation Zones**, a standalone Windows desktop extension that reserves an animated strip at the bottom of a display. Local animations are click-through, leaving the workspace above the strip available for regular app windows. Animation Zones works directly with Windows and runs independently of PowerToys.

[Download the Windows release](https://github.com/kiennkt05/animation-zones/releases/latest)

## Quick start

1. Extract the release ZIP to a folder you plan to keep and run **Animation Zones.exe**.
2. Open **Display settings**, choose a display, set the lower row height, and select **Apply**. Choose your extended display to keep the strip there.
3. Play the built-in **Aurora**, or use **Add animations…** to import H.264 MP4s and animated GIFs. Select a clip and click **Play selected**.
4. Close the library window to leave the animation running in the tray. Use **Release lower row** to temporarily give the full work area back to Windows, or **Exit app** to stop playback and release the row.

Animation Zones remembers the display, row height, and selected animation in your local Windows profile. If the saved display disconnects, the strip waits for that display to return. The default height is 20.7% of the display's available work area, which is about 224 pixels on a 1080-pixel work area.

### Start at sign-in

Create a shortcut to **Animation Zones.exe** and append `--startup` to its **Target** after the closing quote around the executable path. Put the shortcut in your [Windows Startup folder](https://support.microsoft.com/en-us/windows/experience/startup-boot/configure-startup-applications-in-windows). Animation Zones will start in the tray and restore the saved row when its display is available.

### Play a video URL

Open **Video URL…**, paste a YouTube watch, Shorts, live, or share link to a single video, and choose **Play URL**. Select Play in the muted YouTube player. It fills the selected display behind other windows and keeps its controls and aspect ratio. Windows reserves the lower row for the bottom of the player. Regular app windows share the upper work area. The video must allow embedding. [YouTube embedded player](https://developers.google.com/youtube/iframe_api_reference) · [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)

Imported H.264 MP4s and direct HTTP or HTTPS links to H.264 MP4s fill the lower row with a centered crop. The video keeps its aspect ratio. [Direct Moving Castle Strip sample link](https://github.com/kiennkt05/animation-zones/releases/download/v1.1.0/Moving.Castle.Strip.mp4)

When the URL is unavailable, Animation Zones plays the last selected local animation and uses **Aurora** if there is no playable local selection. It remembers the URL across launches and retries temporary connection failures. Select a local animation and click **Play selected** to turn off URL playback.

## Samples and creation prompts

The samples are silent H.264 loops at **1920 × 224**, ready to import. The prompts describe the visuals and export settings for making variations in a video generation or animation tool.

### Aurora

[![Aurora sample frame](samples/aurora.png)](samples/aurora.mp4)

[Get Aurora.mp4](samples/aurora.mp4)

> Create a 10-second, seamless, ambient night panorama for a 1920 × 224 desktop strip. Keep the camera fixed. Above a quiet alpine lake, broad teal and blue aurora ribbons rise and fold gently over layered mountain silhouettes. A small silver crescent and faint stars sit in a deep navy sky. Let the aurora breathe slowly and keep the reflections soft. Spread detail horizontally and leave the edges filled with the landscape. Match position, light, and motion across the loop boundary. Export a silent H.264 MP4 at 1920 × 224, 30 fps, with yuv420p pixel format. Leave the frame free of text, logos, borders, and letterboxing.

### Bioluminescent Tide

[![Bioluminescent Tide sample frame](samples/bioluminescent-tide.png)](samples/bioluminescent-tide.mp4)

[Get Bioluminescent Tide.mp4](samples/bioluminescent-tide.mp4)

> Create a 10-second, seamless, ambient coastline for a 1920 × 224 desktop strip. A low, dark island line separates an indigo sky from a moonlit sea. Several thin turquoise bands of bioluminescent surf undulate at different speeds, with small glints that fade through the foam. Keep the camera locked, the horizon slightly above center, and the movement gentle enough for peripheral vision. Match the wave phase and brightness across the loop boundary. Export a silent H.264 MP4 at 1920 × 224, 30 fps, with yuv420p pixel format. Leave the frame free of text, logos, borders, and letterboxing.

### Moving Castle Strip

[![Moving Castle Strip sample frame](samples/moving-castle-strip.png)](samples/Moving%20Castle%20Strip.mp4)

[Get Moving Castle Strip.mp4](samples/Moving%20Castle%20Strip.mp4) · 60 seconds at 60 fps

> Create a painterly landscape with rolling green hills, distant mountains, drifting clouds, and a sky that fades from teal to warm yellow. A walking castle with colorful flags, a small running boy, and a scarecrow silhouette travel slowly from left to right. Keep the camera locked and let the hills and clouds drift at different speeds. Clear the figures from the frame before they re-enter so the landscape stays continuous at the join. Export a silent 60-second H.264 loop at 1920 × 224, 60 fps, with yuv420p pixel format.

For a different row size, export at the dimensions shown in the library to keep the full composition visible. MP4 playback fills the strip and crops videos with a different aspect ratio. Animation Zones mutes MP4s and loops the whole file with no app-imposed duration limit.

## Windows support

- **Runtime** — 64-bit Windows 10 or 11 with .NET Framework 4.8 and Windows media playback components for MP4.
- **Work area** — Uses the Windows desktop appbar API on the chosen display. Maximized desktop windows respect the reservation. Animation Zones also nudges ordinary overlapping windows above the row. Elevated windows, protected windows, and exclusive full-screen apps can override these behaviors.
- **Storage** — Imported clips, settings, temporary direct-video downloads, and a separate WebView2 browser profile stay under `%LOCALAPPDATA%\Animation Zones`. The app connects to the video host when you configure an online source.
- **Release signing** — The executable is unsigned. You can build it locally from the source below.

## Build from source

Clone the repository on 64-bit Windows and run the build in PowerShell. It uses the installed .NET Framework compiler, retrieves a pinned WebView2 SDK package from NuGet, and writes `build\Animation Zones.exe` and its runtime DLLs. Keep those files together.

```powershell
.\build.ps1
```

The source is in [src](src). The project uses WinForms for the tray and library, WPF media playback for MP4, and [Windows appbars](https://learn.microsoft.com/windows/win32/shell/application-desktop-toolbars) for the reserved row.
