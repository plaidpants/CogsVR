# CogsVR

A VR re-implementation of the steampunk sliding-tile puzzle game **Cogs** (originally by Lazy 8 Studios) for **Meta Quest** (OpenXR / Unity 2022.3 LTS).

> **Legal Notice:** This repository and its releases contain **no copyrighted assets or code from Cogs**. You must own a legal PC/Steam copy of *Cogs* and provide your own `Cogs_Data` folder to play.

## Features
- All 51 original *Cogs* puzzles (flat boards, two-sided frames, 3D cubes, cylinders, pyramids, balloons, steam/fire pipes, chimes, and End Credits)
- On-device runtime asset importer with background-thread extraction and local caching (no Unity Editor required)
- 3D spatialized audio (chimes, steam/fire nozzles, gears, tile slides, clanks) + background music
- VR steampunk clock HUD with move/time counters, Gold/Silver/Bronze medal tracking, and target tune preview (`Play Tune`) on musical levels
- Built-in asynchronous auto-solver (`Solve` / `Stop`) for testing or hints (high scores are only recorded for manual solves)

## Meta Quest Installation
1. Download `CogsVR.apk` from the latest [GitHub Release](https://github.com/plaidpants/CogsVR/releases) and sideload it to your Quest (via SideQuest or `adb install -r CogsVR.apk`).
2. Copy the `Cogs_Data` folder from your Steam installation (`C:\Program Files (x86)\Steam\steamapps\common\Cogs\Cogs_Data`) onto your Quest at:
   ```
   /sdcard/Android/data/com.SwivelChairGames.CogsVR/files/Cogs_Data
   ```
   *(Using ADB: `adb push "C:\Program Files (x86)\Steam\steamapps\common\Cogs\Cogs_Data" /sdcard/Android/data/com.SwivelChairGames.CogsVR/files/`)*
3. Launch **CogsVR** on your Quest. On first launch, the app unpacks and caches your assets in the background (subsequent launches load directly from cache).

## VR Controls
- **Trigger (Ray or Direct Touch):** Slide tiles
- **Left Thumbstick:** Rotate the puzzle box
- **Right Thumbstick Up/Down:** Move puzzle closer / farther
- **Right Thumbstick Left/Right:** Rotate puzzle left / right
- **HUD Buttons:** `Prev`, `Reset`, `Solve`/`Stop`, `Next`, and `Play Tune` (on chime levels)

## Building from Source
- **Unity:** `2022.3.62f3 LTS` with Android Build Support (IL2CPP / ARM64) and OpenXR / XR Interaction Toolkit.
- Open the project, select `File → Build Settings → Android`, and build `Assets/Scenes/CogVRMain.unity`.
