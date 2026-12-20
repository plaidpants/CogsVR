# CogsVR Release Notes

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
