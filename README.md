# MC Texture Viewer

A fast, lightweight, 100% offline Windows desktop app (`.exe`) for browsing Minecraft resource packs and local `assets` / `textures` folders — with **live animated `.png.mcmeta` playback** right in the grid and inspector.

## Features
- **Open Any Folder or Pack**: Browse unpacked `assets` / `textures` folders, `.zip` resource packs, or `.mcpack` files (including drag-and-drop onto the window or directly onto `MCTextureViewer.exe`).
- **Live Animated Textures**: Plays `.png.mcmeta` animations live in both the main grid and the detail modal — supporting `frametime`, custom `frames` (indices and per-frame `time`), `interpolate`, and vertical spritesheet auto-detection (e.g. `16 × 160` = 10 frames).
- **Handles Huge Packs Smoothly**: Fast PNG header scanning + viewport lazy rendering handles 3,500+ texture packs (such as FurfSky Reborn) without lag.
- **PacksMC-Inspired Dark UI**:
  - Pack sidebar with `pack.png` icon, Minecraft `§` color code formatting, texture/animated counts, resolution, pack format, and size.
  - Category tabs: **All**, **Animated**, **Items**, **Blocks**, **Entities**, **GUI**, **Other**.
  - Instant search, **S / M / L** tile sizes, and global Play/Pause toggle.
  - Detail modal with Play/Pause, frame stepping (`◀` / `▶`), speed control (`0.5x` / `1x` / `2x`), full spritesheet strip toggle, live **Frametime & Interpolate editor**, `.mcmeta` viewer, **Copy path**, **Save .png + .mcmeta**, and **Reveal in Explorer**.
- **Multi-Select & Batch Tools**: Use `Ctrl + Click` (or `Shift + Click` / `Ctrl + A`) to select multiple textures, **Batch Speed** to change `frametime` and `interpolate` across all selected animated textures at once, and **Export Selected** to extract `.png` + `.png.mcmeta` files into any folder in one click.
- **100% Native Windows Desktop App**: Pure C# WinForms + GDI+ with dark title bar and Per-Monitor V2 DPI sharpness — no browser, no Edge/Electron, no localhost server. Compiles to ~57 KB with zero external dependencies using Windows' built-in C# compiler.

## Images
<img width="1917" height="1078" alt="image" src="https://github.com/user-attachments/assets/1b6de8eb-e461-4e8d-8904-474db1916241" />
<img width="1917" height="1078" alt="image" src="https://github.com/user-attachments/assets/ef6f74e5-d406-4e41-9900-90beb3115877" />
<img width="1917" height="1078" alt="image" src="https://github.com/user-attachments/assets/3b1a0bff-0ab6-40f8-b9a7-4477e490ff25" />

## Quick Start
1. Download `MCTextureViewer.exe` from the **Releases** page (or build it yourself below).
2. Double-click `MCTextureViewer.exe` (or drag a folder / `.zip` directly onto the `.exe`).
3. Click **Open Folder** or **Open .zip / .mcpack**.

## Build from Source (Windows)
No extra SDKs required — uses Windows' built-in .NET Framework `csc.exe`:
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
Output: `dist\MCTextureViewer.exe`

## Publishing Releases on GitHub
This repo includes a GitHub Actions workflow (`.github/workflows/release.yml`) that automatically builds `MCTextureViewer.exe` and attaches it to a GitHub Release whenever you push a version tag:

```bash
git init
git add .
git commit -m "Initial commit: MC Texture Viewer"
git branch -M main
git remote add origin https://github.com/<your-username>/mc-texture-viewer.git
git push -u origin main

# Trigger an automatic GitHub Release with MCTextureViewer.exe attached:
git tag v1.0.0
git push origin v1.0.0
```
