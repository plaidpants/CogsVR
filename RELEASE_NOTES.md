# CogsVR Release Notes

## v0.3.0

New puzzles generated from the ones you've solved, on-device ASTC texture compression for Quest,
steampunk VR controllers, a Gold-tier multi-tile solver, and polished PC/Editor framing. As before,
everything is built at runtime from your own copy of *Cogs*; nothing from the game ships in this
repository or the APK.

### New features
- **Generate Puzzle:** create fresh playable puzzles derived from levels you have already solved.
- **Steampunk VR controllers & haptics:** Quest controller models styled in brass/wood from your
  *Cogs* textures, a brass pointer ray, and haptic feedback on button hovers and presses.
- **Original fonts & stage polish:** uses *Cogs*' own TrueType fonts on the menu plates, curves the
  puzzle-select list to match the scroll, and aligns the stage with the player.

### Performance (Quest & PC)
- **On-device ASTC texture compression (Quest):** imported textures are compressed once during
  import using ARM `astc-encoder` (NEON-accelerated `libastcenc_cogvr.so`, Apache-2.0) into a
  cached `.cgastc` format (ASTC 4×4 for normal maps & fine UI detail, ASTC 6×6 for colour maps &
  backdrops; CPU-readback font/parchment textures stay uncompressed). Cuts Quest texture GPU memory
  and bandwidth by ~6–8× and speeds up subsequent launches via `Texture2D.LoadRawTextureData`.
- **Fast DXT compression (PC/Editor):** compresses eligible cached PNGs via `Texture2D.Compress(false)`
  on desktop while dropping their CPU copies.

### Solver & scoring
- **Multi-tile Gold & Challenge solver:** searches collinear multi-tile pushes directly, achieving
  Gold-star move counts on all 51 Inventor levels and ≤ 10 moves on all 51 Moves Challenge levels.
- **Fixed Time/Move Gold targets:** `LevelInfoParser` previously had the Time and Move medal columns
  swapped compared to `levelInfo.txt`; HUD targets and medal awards now match the original game.
- **Fixed dynamic chime matching** on symmetric hammer layouts (such as *Moving Targets*).

### Fixes & PC/Editor improvements
- **Independent music & effects volume** controls in Options, and pause can no longer open just as a
  challenge ends.
- **Machine pauses cleanly** while paused, plus VR/OpenXR rendering and resource-cleanup fixes.
- **Smooth PC/Editor camera framing:** automatically frames each menu screen and the initial
  puzzle + timer tower after menu motion settles (without moving when you zoom the puzzle during
  play), and the mouse scroll wheel now scrolls the puzzle-select list.

### Installing
Same as before. Sideload `CogsVR.apk`, copy your Steam `Cogs_Data` folder to
`/sdcard/Android/data/com.SwivelChairGames.CogsVR/files/Cogs_Data`, and launch. This version bumps
the cache (`v14`) and will re-import and ASTC-compress your *Cogs* textures once on first launch.

## v0.2.0

The original game's mechanical menus, rebuilt in VR, plus the challenge modes, a dark stage
with the original backdrops, and a lot of polish. As before, everything is built at runtime from
your own copy of *Cogs*; nothing from the game ships in this repository or the APK.

### The original menus, in VR
- **Mechanical menu machine:** main menu, How to Play, Options, the puzzle-select scroll, the
  details and awards cards, the timer tower HUD, the pause stack, the results debrief and the
  challenge success / out-of-time panels. They are rebuilt from your own Cogs data and driven
  by the original's own animations: frames swing in and out, buttons press, dials turn.
- **Puzzle-select scroll:** titles and award symbols drawn on the parchment, a highlight bar,
  the slider, the scroll knobs (hold to keep scrolling), and the thumbsticks scroll the list.
- **Rolling number drums** for the cogs total, best time and moves, the HUD time and move
  counters, and the spinning award targets.
- **Awards:** finished / time / moves cogs in bronze, silver and gold, the ten-star meter for
  each puzzle, and Master Mechanic for gold time and moves in a single run.
- **Options:** music and effects volume needles that you can click or drag.
- **Tune puzzles:** the preview plaque plays the target tune, and a flag pops up for each chime
  as it rings. The original's note glyph shows in the hints and How to Play.
- Buttons glow when you point at them, but only when they can be pressed on the current screen.

### Challenge modes
- **Time and Moves challenges**, each with its own starting layouts from the puzzle files.
- The HUD clock's hand runs down the time or moves left.
- Their own details and awards cards show your best time or moves for the challenge, the award
  cog and three stars.
- The Challenge button loses its padlock once you have earned cogs.
- A puzzle solved on the last allowed move counts: the machine gets a moment to show it is
  solved before "out of moves". Retrying after running out no longer fails again at once.

### Stage and presentation
- **Dark stage:** a black backdrop, dim ambient light and one warm spotlight on the puzzle and
  menus. Panels swinging in and out fade from and into the shadows instead of popping.
- **Backdrops:** each puzzle's own background picture (gears, pipes or scroll, in wood or metal,
  or the starfield) far behind everything, its edges faded into the dark. It cross-fades
  between puzzles.
- **The iris:** the puzzle waits behind the closed iris, and you bring it closer. Pausing hides
  it again, and it comes back exactly where you had it. A thin brass rim now frames the
  blades. As the iris opens, the blades slide under the rim and fade, then the rim fades last.
- **Finishing shows play out:** the jack-in-the-box pops, balloons float clear, rockets lift
  off, and chime tunes ring to the end. Then the machine fades away as the iris closes, and
  the results come up.
- **Credits:** the credits puzzle waits for you to read the credits. Press Continue (the Pause
  button) when you're done.
- **Loading panel:** a progress bar and the current step while your Cogs data is imported and
  loaded, instead of a black screen. If the import fails it tells you why.
- **Materials closer to the original:** the bump maps are decoded correctly, and normal-map
  strength, metal and gloss come from the original materials. Copper pipes and balloons look
  glossy again, and deflated balloons stay round.
- Quest-style controller models. The ray starts at the controller's aim pose and stays
  straight, even while you hold something.

### Solver
- A **Solve** button sits under the Moves panel (under the clock in the challenges). Press it
  again to stop the solver; pausing stops it too. Solver runs aren't recorded.
- The solver slides whole lines of tiles in one move where it can, so solutions take fewer moves.

### Fixes
- Panels no longer flash solid before fading in or turn see-through mid-swing. Text no longer
  disappears while its card swings in.
- The game keeps updating while the Quest system menu is open; the puzzle clock pauses meanwhile.
- Label text shrinks to fit its plate and stays clear of the rivets. Ink colours read dark
  again.

### For testers (Unity Inspector, on the game manager; off unless noted)
- **Show Solve Button** (on by default).
- **Solver Runs Count:** records solver solves as if you had solved them by hand.
- **Auto Play Levels:** solves each puzzle with the solver and moves on to the next, through to
  the last.

### Installing
Same as before. Sideload `CogsVR.apk`, copy your Steam `Cogs_Data` folder to
`/sdcard/Android/data/com.SwivelChairGames.CogsVR/files/Cogs_Data`, and launch. This version
re-imports your Cogs data once on first launch.

## v0.1.0

First release: all 51 puzzles playable at tabletop scale on the Quest, with the on-device
importer, spatial audio, a world-space clock HUD and the auto-solver.
