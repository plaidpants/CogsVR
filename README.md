# CogsVR

**CogsVR** is a standalone **Meta Quest** (OpenXR / Unity 2022.3 LTS) virtual reality re-implementation of the steampunk sliding-tile puzzle game **Cogs** (originally created by Lazy 8 Studios).

Play all **51 original 2D and 3D steampunk contraptions**—flat boards, two-sided frames, rotating cubes, cylinders, pyramids, balloons, steam/fire pipes, musical chime boxes, and rockets—right in front of you at tabletop scale in VR, with full 6DoF head tracking, 3D spatialized audio, and an on-device asset importer that requires **no Unity Editor** to set up.

> **Legal Notice:** This repository and its GitHub Releases contain **zero copyrighted assets, levels, textures, meshes, audio, or source code from Cogs**. To play, you must own a legal PC/Steam copy of *Cogs* and copy your own `Cogs_Data` folder onto your Quest headset.

---

## Features
- **All 51 Original Puzzles + Generate Puzzle:** Full simulation of meshing single & compound gear trains (2:1, 1:2, 1:3, 3:1, internal ring gears), pressurized multi-color steam & color-mixing pipes, flame thrusters, inflating balloons, propellers, rockets, jack-in-the-box, musical peg-and-hammer chimes, the scrolling parchment End Credits, plus a **Generate Puzzle** mode that creates new puzzles from ones you've solved.
- **On-Device Runtime Importer with ASTC Compression:** Drop your Steam `Cogs_Data` folder onto your Quest once—on first launch, CogsVR extracts puzzles, localization text, 3D meshes, textures/normal maps (compressed on-device to ASTC with ARM `astc-encoder` for ~6–8× lower Quest GPU memory), prefab materials, and FMOD audio on a background thread (keeping VR head tracking smooth) and caches them locally for fast subsequent startups.
- **3D Spatialized Steampunk Audio:** Chime bells, steam/fire nozzles, meshing gears, tile slides, and clanks emit from their 3D world positions on the contraption, paired with original background music (automatically muted on musical chime levels).
- **The Original Mechanical Menus in VR:** The main menu, How to Play, Options, the puzzle-select scroll, details and awards cards, the timer-tower HUD, pause stack, results debrief and challenge panels, rebuilt at runtime from your own `Cogs_Data` and driven by the original animations, with rolling number drums, bronze/silver/gold award cogs, the ten-star meter and Master Mechanic.
- **Time & Moves Challenges:** Each with its own starting layouts, a run-down clock and its own best-time/moves records.
- **Dark Stage & Original Backdrops:** A single spotlight on the puzzle and menus, each puzzle's own background picture behind it, the iris with a brass rim, and finishing shows (jack-in-the-box, balloons, rockets, chime tunes) that play out before the results.
- **Asynchronous Auto-Solver (`Solve` / `Stop`):** Background-threaded puzzle solver for hints or testing that animates the solution (sliding whole lines where it can) without freezing VR head tracking (using the solver disables high-score recording for that run).

---

## Meta Quest Installation (Quest 2 / 3 / 3S / Pro)
1. **Install the APK:** Download `CogsVR.apk` from the latest [GitHub Release](https://github.com/plaidpants/CogsVR/releases) and sideload it onto your headset using [SideQuest](https://sidequestvr.com/) or ADB:
   ```bash
   adb install -r CogsVR.apk
   ```
2. **Copy Your Steam `Cogs_Data` Folder:** Locate `Cogs_Data` inside your Steam installation (typically `C:\Program Files (x86)\Steam\steamapps\common\Cogs\Cogs_Data`) and copy the entire `Cogs_Data` folder to your Quest at:
   ```
   /sdcard/Android/data/com.SwivelChairGames.CogsVR/files/Cogs_Data
   ```
   Using ADB:
   ```bash
   adb push "C:\Program Files (x86)\Steam\steamapps\common\Cogs\Cogs_Data" /sdcard/Android/data/com.SwivelChairGames.CogsVR/files/
   ```
   *(You can also copy it over USB in Windows File Explorer under `Quest → Internal shared storage → Android → data → com.SwivelChairGames.CogsVR → files → Cogs_Data`. If the folder doesn't exist yet, launch CogsVR once so Android creates it.)*
3. **Launch CogsVR:** On first launch, the headset will unpack and cache your *Cogs* assets automatically (~15–30 seconds). Every launch after that loads directly from cache. If you later copy a different `Cogs_Data` over the old one, CogsVR notices the change and re-imports on the next launch. Once imported, you can delete `Cogs_Data` from the headset to save space; the cache keeps working.

---

## VR Controls
| Input | Action |
| :--- | :--- |
| **Trigger (Ray Pointer or Direct Touch)** | Slide a tile (or push a line of tiles) |
| **Left Thumbstick** | Rotate the puzzle contraption |
| **Right Thumbstick Up / Down** | Move puzzle closer / farther |
| **Right Thumbstick Left / Right** | Rotate puzzle left / right |
| **Menu Buttons & Dials** | Point and pull the trigger to press; drag the Options volume needles |
| **Thumbstick Up / Down (puzzle select)** | Scroll the puzzle list |
| **Timer-Tower Buttons** | `Pause` / `Unpause`, `Retry`, `Quit`, `Solve` / `Stop`, and the tune preview (on chime puzzles) |

---

## Building from Source
- **Engine:** Unity `2022.3.62f3 LTS` with **Android Build Support** (IL2CPP / ARM64), **OpenXR**, **XR Interaction Toolkit**, and **Universal Render Pipeline (URP)**.
- **Steps:**
  1. Clone the repository and open it in Unity `2022.3.62f3`.
  2. Open `Assets/Scenes/CogVRMain.unity`.
  3. Switch platform to **Android** in `File → Build Settings` and click **Build** (or **Build and Run** with your Quest connected).
  4. *(Optional PC Editor Play Mode)*: If Steam *Cogs* is installed at `C:\Program Files (x86)\Steam\steamapps\common\Cogs`, hitting **Play** in the Editor automatically finds `Cogs_Data` and imports it to your local `persistentDataPath`.

---

## Credits & Open-Source Libraries
- **Original Game:** *Cogs* by Lazy 8 Studios (all original game assets belong to their respective copyright holders).
- **Runtime Asset Extraction & Compression:** [AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET), [AssetRipper.TextureDecoder](https://github.com/AssetRipper/TextureDecoder), [ARM astc-encoder](https://github.com/ARM-software/astc-encoder), [Fmod5Sharp](https://github.com/SamboyCoding/Fmod5Sharp), and [StbImageWriteSharp](https://github.com/StbSharp/StbImageWriteSharp).
- **Full list and licenses:** every bundled library, its version and license is listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
