using System;
using System.Collections.Generic;
using CogVR.CogsData;
using CogVR.Simulation;
using TMPro;
using UnityEngine;

namespace CogVR.VR
{
    public enum CogsGameMode
    {
        Basic,  // "Inventor mode"
        Time,   // challenge: solve within the time limit
        Moves   // challenge: solve within the move limit
    }

    /// <summary>
    /// Saved progress per level. Basic-mode bests use the same PlayerPrefs keys as
    /// CogVRGameManager; awards follow the gold/silver/bronze targets in levelInfo.
    /// </summary>
    public static class CogsProgress
    {
        public static string BestMovesKey(LevelEntry e) => $"CogVR_BestMoves_{e.Id}";
        public static string BestTimeKey(LevelEntry e) => $"CogVR_BestTime_{e.Id}";
        public static string ChallengeKey(LevelEntry e, CogsGameMode m) => $"CogVR_Challenge{m}_{e.Id}";

        public static bool IsDone(LevelEntry e) => e != null && PlayerPrefs.HasKey(BestMovesKey(e));
        public static int BestMoves(LevelEntry e) => e != null && PlayerPrefs.HasKey(BestMovesKey(e)) ? PlayerPrefs.GetInt(BestMovesKey(e)) : -1;
        public static float BestTime(LevelEntry e) => e != null && PlayerPrefs.HasKey(BestTimeKey(e)) ? PlayerPrefs.GetFloat(BestTimeKey(e)) : -1f;
        public static int ChallengeBest(LevelEntry e, CogsGameMode m) => e != null ? PlayerPrefs.GetInt(ChallengeKey(e, m), -1) : -1;
        public static string MasterKey(LevelEntry e) => $"CogVR_MasterMechanic_{e.Id}";

        /// <summary>Gold time and gold moves in the same run ("Master Mechanic"): the tenth star.</summary>
        public static bool IsMasterMechanic(LevelEntry e) => e != null && PlayerPrefs.GetInt(MasterKey(e), 0) != 0;

        public static void RecordMasterMechanic(LevelEntry e)
        {
            if (e == null) return;
            PlayerPrefs.SetInt(MasterKey(e), 1);
            PlayerPrefs.Save();
        }

        /// <summary>Stars for a level (0-10): 3 for finishing, up to 3 each for time and moves, 1 for Master Mechanic.</summary>
        public static int StarCount(LevelEntry e)
        {
            if (!IsDone(e)) return 0;
            return 3 + TimeScore(e, BestTime(e)) + MovesScore(e, BestMoves(e)) + (IsMasterMechanic(e) ? 1 : 0);
        }

        /// <summary>3 = gold, 2 = silver, 1 = bronze, 0 = none.</summary>
        public static int TimeScore(LevelEntry e, float seconds)
        {
            if (e == null || seconds < 0f) return 0;
            int s = Mathf.RoundToInt(seconds);
            if (s <= e.TimeGold) return 3;
            if (s <= e.TimeSilver) return 2;
            if (s <= e.TimeBronze) return 1;
            return 0;
        }

        public static int MovesScore(LevelEntry e, int moves)
        {
            if (e == null || moves < 0) return 0;
            if (moves <= e.MoveGold) return 3;
            if (moves <= e.MoveSilver) return 2;
            if (moves <= e.MoveBronze) return 1;
            return 0;
        }

        /// <summary>The "cogs" total that unlocks levels: 3 per finished level plus its time and move awards.</summary>
        public static int TotalAwards(IList<LevelEntry> levels)
        {
            int total = 0;
            if (levels == null) return 0;
            foreach (var e in levels)
            {
                if (e == null || e.IsGenerated || !IsDone(e)) continue;   // generated puzzles don't unlock levels
                total += StarCount(e);
                if (ChallengeBest(e, CogsGameMode.Time) >= 0) total += 3;
                if (ChallengeBest(e, CogsGameMode.Moves) >= 0) total += 3;
            }
            return total;
        }

        public static void RecordChallenge(LevelEntry e, CogsGameMode m, int value)
        {
            if (e == null || m == CogsGameMode.Basic) return;
            int prev = ChallengeBest(e, m);
            if (prev < 0 || value < prev)
            {
                PlayerPrefs.SetInt(ChallengeKey(e, m), value);
                PlayerPrefs.Save();
            }
        }
    }

    /// <summary>
    /// Runs the original Cogs mechanical menus on the rebuilt level0 UI: main menu, challenge
    /// modes, how to play, options, puzzle select, in-game HUD with pause, and the debrief.
    /// Written from how the game behaves; the animations, meshes and strings it uses are read
    /// at runtime from the player's own Cogs_Data.
    /// </summary>
    public class CogsMenuController : MonoBehaviour
    {
        private enum MenuScreen { None, Intro, Challenge, Howto, HowtoP2, Options, Select, Hud, Pause, Debrief, ChallengeSuccess, ChallengeFail }

        // ---- where things live in the original UI hierarchy (paths under the "UI" root)
        private const string PIris = "IrisBase/Iris";
        private const string PEntry = "uiEntryMainBase/uiEntryMain";
        private const string PMenu = PEntry + "/uiEntryMenuBase/uiEntryMenu";
        private const string PHowto = "uiHowToBase/uiHowTo";
        private const string PHowtoMenu = PHowto + "/uiHowToMenuBase/uiHowToMenu";
        private const string POptions = "uiOptionsBase/uiOptions";
        private const string POptionsMenu = POptions + "/uiOptionsMenuBase/uiOptionsMenu-ipad";
        private const string PSelect = "uiFrameSelectBase/uiSelect";
        private const string PDetails = "uiFrameDetailsBase/uiDetailsShaft";
        private const string PDetailsText = PDetails + "/uiDetailsTextBase/uiDetails";
        private const string PAwards = "uiFrameAwardsBase/uiAwards";
        private const string PHud = "uiFrameHudBase/uiFrameHud";
        private const string PHudUpper = PHud + "/uiFrameHudUpperBase/uiMeshHudUpperShaft";
        private const string PHudLower = PHud + "/uiFrameHudLowerBase/uiMeshHudLowerShaft";
        private const string PHudTimer = PHudUpper + "/uiFrameHudTimerBase/uiMeshHudTimer";
        private const string PHudCounter = PHudUpper + "/uiFrameHudCounterBase/uiMeshHudCounter";
        private const string PHudClock = PHudUpper + "/uiFrameChallengeTimerBase/uiMeshHudClock";
        private const string PHudPause = PHudLower + "/uiFrameHudPauseBase/uiMeshHudPause";
        private const string PHudPauseButton = PHudPause + "/uiFrameHudPauseButtonBase/uiMeshHudUnpause";
        private const string PHudQuit = PHudLower + "/uiFrameHudQuitBase/uiMeshHudQuit";
        private const string PHudCounterweight = PHudLower + "/uiFrameHudCounterweightBase/uiMeshHudCounterweight";
        private const string PDebrief = "uiFrameDebriefBase/uiDebrief";
        private const string PSuccess = "uiFrameChallengeSuccessBase/uiFrameChallengeSuccess";
        private const string PFail = "uiFrameChallengeFailBase/uiFrameChallengeFail";

        // Copies the original swaps between while scrolling, and challenge-only panels; this
        // version shows one details/awards pair, so these stay hidden.
        private static readonly string[] UnusedBases = { };

        // TextMeshPro objects in the original UI, by object name, and the stringLibrary key each shows.
        private static readonly Dictionary<string, string> LabelKeys = new Dictionary<string, string>
        {
            { "TextInventorMode", "strInventorMode" }, { "TextChallengeMode", "strChallengeMode" },
            { "TextGeneratePuzzle", "strGeneratePuzzle" },
            { "TextHowTo", "strHowTo" }, { "TextOptions", "strOptions" }, { "TextQuit", "strQuit" },
            { "TextModeTime", "strTimeMode" }, { "TextModeMoves", "strMovesMode" },
            { "TextDescriptionTime", "strTimeDescription" }, { "TextDescriptionMoves", "strMovesDescription" },
            { "TextMainMenu", "strMainMenu" },
            { "TextSelectHeader", "strSelectPuzzle" }, { "TextSelectBack", "strBack" }, { "TextSelectPlay", "strPlay" },
            { "TextDetailsAwards", "strAwards" }, { "TextDetailsOverview", "strOverview" },
            { "TextDetailsBestTime", "strBestTime" }, { "TextDetailsBestMoves", "strBestMoves" },
            { "textChallengeFailQuit", "strQuit" }, { "textChallengeFailRetry", "strRetry" },
            { "textChallengeFailHeader", "strOutOfTime" },
            { "textDebriefHeader", "strSuccess" }, { "textDebriefSolution", "strSolutionFound" },
            { "textDebriefTime", "strTime" }, { "textDebriefMoves", "strMoves" },
            { "textDebriefMasterMechanic", "strMasterMechanic" }, { "textDebriefContinue", "strContinue" },
            { "textChallengeSuccessHeader", "strSuccess" }, { "textChallengeSuccessContinue", "strContinue" },
            { "textHudTime", "strTime" }, { "textHudMoves", "strMoves" }, { "textHudPause", "strPause" },
            { "textHudUnpause", "strUnpause" }, { "textHudRetry", "strRetry" }, { "textHudQuit", "strQuit" },
            { "textOptionsVolume", "strVolume" }, { "textOptionsMusic", "strMusic" },
            { "textOptionsEffects", "strEffects" }, { "textOptionsBack", "strBack" },
            { "textHowtoBack", "strBack" }, { "textHowtoNext", "strMore" },
            { "textHowtoBackP2", "strBack" }, { "textHowtoNextP2", "strMore" },
            { "textHowtoPause", "strPause" }, { "textHowtoRetry", "strRetry" }, { "textHowtoQuit", "strQuit" },
            { "TextHowto1", "strHowto1" }, { "TextHowto2", "strHowto2" }, { "TextHowto3", "strHowto3" },
            { "TextHowto4", "strHowto4" }, { "TextHowto5", "strHowto5" }, { "TextHowto6", "strHowto6" },
            { "TextHowto7", "strHowto7" },
            { "TextAwardChallengeBest", "strBestTime" },
        };

        // Text box margins (left, top, right, bottom) from the original scene. They set where each
        // label sits in its 20 x 5 box (the puzzle title on its plaque, the award targets in their
        // column) and how wide it may be: with auto-sizing, a word too long for its plate shrinks.
        // (The award targets' top margin is nudged from 0.6 for this font's taller line box.)
        private static readonly Dictionary<string, Vector4> LabelMargins = new Dictionary<string, Vector4>
        {
            { "TextAwardChallengeBest", new Vector4(9.24f, 2.23f, 9.19f, 2.24f) },
            { "TextChallengeMode", new Vector4(8.68f, 2.23f, 8.61f, 2.3f) },
            { "TextGeneratePuzzle", new Vector4(8.68f, 2.23f, 8.61f, 2.3f) },
            { "TextDescriptionMoves", new Vector4(8.87f, 1.46f, 8.77f, 1.23f) },
            { "TextDescriptionTime", new Vector4(8.79f, 1.46f, 8.82f, 1.23f) },
            { "TextDetails", new Vector4(8.16f, 1.22f, 8.12f, 1.03f) },
            { "TextDetailsAwards", new Vector4(9.55f, 2.23f, 9.44f, 2.24f) },
            { "TextDetailsBestMoves", new Vector4(9.32f, 2.23f, 9.27f, 2.24f) },
            { "TextDetailsBestTime", new Vector4(9.33f, 2.23f, 9.27f, 2.24f) },
            { "TextDetailsOverview", new Vector4(9.41f, 2.23f, 9.34f, 2.24f) },
            { "TextHowTo", new Vector4(8.69f, 2.23f, 8.64f, 2.3f) },
            { "TextHowto1", new Vector4(9.01f, 1.42f, 9.03f, 1.48f) },
            { "TextHowto2", new Vector4(9.0f, 1.42f, 9.06f, 1.47f) },
            { "TextHowto3", new Vector4(9.02f, 1.41f, 9.03f, 1.48f) },
            { "TextHowto4", new Vector4(8.99f, 1.6f, 9.01f, 1.73f) },
            { "TextHowto5", new Vector4(8.97f, 1.89f, 9.03f, 1.86f) },
            { "TextHowto6", new Vector4(8.99f, 1.5f, 9.08f, 1.45f) },
            { "TextHowto7", new Vector4(8.99f, 1.43f, 9.08f, 1.46f) },
            { "TextInventorMode", new Vector4(8.68f, 2.23f, 8.64f, 2.3f) },
            { "TextLabel", new Vector4(8.38f, 0.54f, 8.32f, 3.84f) },
            { "TextMainMenu", new Vector4(9.03f, 2.3f, 8.95f, 2.27f) },
            { "TextModeMoves", new Vector4(9.4f, 2.3f, 9.4f, 2.27f) },
            { "TextModeTime", new Vector4(9.4f, 2.3f, 9.4f, 2.27f) },
            { "TextOptions", new Vector4(8.7f, 2.23f, 8.65f, 2.3f) },
            { "TextPregameMoves", new Vector4(8.82f, 0.7f, 10.1f, 2.76f) },
            { "TextPregameTime", new Vector4(8.82f, 0.7f, 10.1f, 2.76f) },
            { "TextQuit", new Vector4(8.73f, 2.23f, 8.68f, 2.3f) },
            { "TextSelectBack", new Vector4(9.62f, 2.23f, 9.5f, 2.24f) },
            { "TextSelectHeader", new Vector4(8.41f, 2.23f, 8.29f, 2.24f) },
            { "TextSelectPlay", new Vector4(9.62f, 2.23f, 9.5f, 2.24f) },
            { "textChallengeFailHeader", new Vector4(8.39f, 2.04f, 8.22f, 2.02f) },
            { "textChallengeFailQuit", new Vector4(9.55f, 2.23f, 9.44f, 2.24f) },
            { "textChallengeFailRetry", new Vector4(9.55f, 2.23f, 9.44f, 2.24f) },
            { "textChallengeSuccessContinue", new Vector4(9.34f, 2.23f, 9.3f, 2.24f) },
            { "textChallengeSuccessHeader", new Vector4(8.49f, 2.23f, 8.5f, 2.24f) },
            { "textDebriefContinue", new Vector4(9.3f, 2.23f, 9.27f, 2.24f) },
            { "textDebriefHeader", new Vector4(8.49f, 2.23f, 8.5f, 2.24f) },
            { "textDebriefMasterMechanic", new Vector4(8.53f, 2.23f, 8.57f, 2.24f) },
            { "textDebriefMoves", new Vector4(9.49f, 2.23f, 9.47f, 2.24f) },
            { "textDebriefSolution", new Vector4(9.47f, 2.12f, 9.44f, 2.13f) },
            { "textDebriefTime", new Vector4(9.48f, 2.23f, 9.5f, 2.24f) },
            { "textHowtoBack", new Vector4(9.48f, 2.23f, 9.56f, 2.24f) },
            { "textHowtoBackP2", new Vector4(9.47f, 2.23f, 9.56f, 2.24f) },
            { "textHowtoNext", new Vector4(9.48f, 2.23f, 9.59f, 2.24f) },
            { "textHowtoNextP2", new Vector4(9.48f, 2.23f, 9.6f, 2.24f) },
            { "textHowtoPause", new Vector4(9.6f, 2.23f, 9.72f, 2.24f) },
            { "textHowtoQuit", new Vector4(9.62f, 2.37f, 9.77f, 2.36f) },
            { "textHowtoRetry", new Vector4(9.62f, 2.37f, 9.77f, 2.36f) },
            { "textHudMoves", new Vector4(9.62f, 2.23f, 9.5f, 2.24f) },
            { "textHudPause", new Vector4(9.51f, 2.23f, 9.4f, 2.24f) },
            { "textHudQuit", new Vector4(9.51f, 2.23f, 9.4f, 2.24f) },
            { "textHudRetry", new Vector4(9.51f, 2.23f, 9.4f, 2.24f) },
            { "textHudTime", new Vector4(9.62f, 2.23f, 9.5f, 2.24f) },
            { "textHudUnpause", new Vector4(9.51f, 2.23f, 9.4f, 2.24f) },
            { "textOptionsBack", new Vector4(9.54f, 2.23f, 9.5f, 2.24f) },
            { "textOptionsEffects", new Vector4(9.45f, 2.23f, 9.45f, 2.24f) },
            { "textOptionsMusic", new Vector4(9.43f, 2.23f, 9.49f, 2.24f) },
            { "textOptionsVolume", new Vector4(9.08f, 2.23f, 9.1f, 2.24f) },
        };

        private const float PlateRivetClearance = 0.05f;

        // Line spacing (in TextMeshPro's 1/100 em units) for the multi-line texts.
        private static readonly Dictionary<string, float> LabelLineSpacing = new Dictionary<string, float>
        {
            { "TextDetails", -10f }, { "TextDescriptionTime", -10f }, { "TextDescriptionMoves", -10f },
            { "TextHowto1", -10f }, { "TextHowto2", -10f }, { "TextHowto3", -10f }, { "TextHowto4", -10f },
            { "TextHowto5", -10f }, { "TextHowto6", -10f }, { "TextHowto7", -10f },
            // The original's 33 assumes its own font (see OriginalFontLineSpacing); the default
            // font's lines are shorter, so the award targets need more to land on their plaques.
            { "TextPregameTime", 60f }, { "TextPregameMoves", 60f },
        };

        // How far to raise the award-target columns, as a share of a line (old-style figures).
        private const float PregameFigureRaise = 0.19f;

        // The original's spacing, for when its own font (Mary Jane) is in use.
        private static readonly Dictionary<string, float> OriginalFontLineSpacing = new Dictionary<string, float>
        {
            { "TextPregameTime", 33f }, { "TextPregameMoves", 33f },
        };

        // Fallback words if a key is missing from the player's stringLibrary.
        private static readonly Dictionary<string, string> FallbackText = new Dictionary<string, string>
        {
            { "strInventorMode", "INVENTOR MODE" }, { "strChallengeMode", "CHALLENGE MODE" },
            { "strGeneratePuzzle", "Generate Puzzle" }, { "strHowTo", "HOW TO PLAY" },
            { "strOptions", "OPTIONS" }, { "strQuit", "QUIT" }, { "strTimeMode", "TIME" }, { "strMovesMode", "MOVES" },
            { "strMainMenu", "MAIN MENU" }, { "strSelectPuzzle", "SELECT PUZZLE" }, { "strBack", "BACK" },
            { "strPlay", "PLAY" }, { "strAwards", "AWARDS" }, { "strOverview", "OVERVIEW" }, { "strBestTime", "BEST TIME" },
            { "strBestMoves", "BEST MOVES" }, { "strRetry", "RETRY" }, { "strOutOfTime", "OUT OF TIME" },
            { "strOutOfMoves", "OUT OF MOVES" }, { "strSuccess", "SUCCESS!" }, { "strSolutionFound", "SOLUTION FOUND" },
            { "strTime", "TIME" }, { "strMoves", "MOVES" }, { "strMasterMechanic", "MASTER MECHANIC" },
            { "strContinue", "CONTINUE" }, { "strPause", "PAUSE" }, { "strUnpause", "RESUME" }, { "strVolume", "VOLUME" },
            { "strMusic", "MUSIC" }, { "strEffects", "EFFECTS" }, { "strMore", "MORE" },
        };

        private static readonly Color InkBrown = new Color(0.35686275f, 0.24313727f, 0.1137255f, 1f);
        private static readonly Color InkDark = new Color(0.2830189f, 0.20683804f, 0.12014949f, 1f);
        private static readonly Color InkBlack = Color.black;

        private const int TimeChallengeLimitSec = 30;
        private const int MovesChallengeLimit = PuzzleBoard.MovesChallengeLimit;
        // How long a board on its last move gets to show it is solved before "out of moves".
        private const float OutOfMovesSettleMs = 2500f;
        private const float OutOfMovesSettleTuneMs = 8000f;   // a tune has to be heard through
        private float _outOfMovesAt = -1f;

        public bool IsRunning { get; private set; }
        public CogsGameMode Mode => _mode;
        public bool IsTransitioning
        {
            get
            {
                if (_clock < _lockedUntil || _timeline.Count > 0) return true;
                if (IsFrameMoving(_entry) || IsFrameMoving(_menu) ||
                    IsFrameMoving(_howto) || IsFrameMoving(_howtoMenu) ||
                    IsFrameMoving(_options) || IsFrameMoving(_optionsMenu) ||
                    IsFrameMoving(_select) || IsFrameMoving(_debrief) ||
                    IsFrameMoving(_success) || IsFrameMoving(_fail) ||
                    IsFrameMoving(_hud) || IsFrameMoving(_hudUpper) || IsFrameMoving(_hudLower) ||
                    IsFrameMoving(_hudTimer) || IsFrameMoving(_hudCounter) ||
                    IsFrameMoving(_hudPause) || IsFrameMoving(_hudQuit))
                    return true;
                for (int i = 0; i < _logos.Count; i++)
                    if (IsFrameMoving(_logos[i])) return true;
                if (_activeSet >= 0 && _activeSet < _sets.Length && _sets[_activeSet] != null)
                {
                    var s = _sets[_activeSet];
                    if (IsFrameMoving(s.Details) || IsFrameMoving(s.Awards) || IsFrameMoving(s.Text))
                        return true;
                }
                return false;
            }
        }
        private static bool IsFrameMoving(CogsUiWidget w) => w != null && w.IsAnimating;
        public string CurrentScreenKey => _screen.ToString();
        public bool IsGameplayScreen => _screen == MenuScreen.Hud || _screen == MenuScreen.Pause;

        /// <summary>
        /// Scrolls the puzzle select list from a PC/Editor mouse wheel delta.
        /// Returns true if the select screen is active (consuming the scroll input).
        /// </summary>
        public bool TryScrollSelectList(float scrollY)
        {
            if (!IsRunning || _screen != MenuScreen.Select) return false;
            if (_scroller != null && CanClick(MenuScreen.Select))
                _scroller.Nudge(scrollY > 0f ? -1 : 1);
            return true;
        }

        /// <summary>
        /// Computes world-space bounds of the important elements for the current screen so the
        /// PC/Editor camera can frame them cleanly (leaving long support bars and the outer iris mostly offscreen).
        /// </summary>
        public bool TryGetDesktopFocusBounds(
            bool hasFrozenPuzzle,
            Bounds frozenPuzzleBounds,
            out Bounds bounds,
            out float padding)
        {
            bounds = default;
            padding = 1.18f;
            if (!IsRunning || _rig == null || !_rig.IsBuilt) return false;

            Bounds b = default;
            bool any = false;
            void Encapsulate(Transform root)
            {
                if (root == null || !root.gameObject.activeInHierarchy) return;
                var renderers = root.GetComponentsInChildren<Renderer>(false);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null || !r.enabled) continue;
                    if (!any) { b = r.bounds; any = true; }
                    else b.Encapsulate(r.bounds);
                }
            }

            switch (_screen)
            {
                case MenuScreen.Intro:
                case MenuScreen.Challenge:
                    // Wooden button plates + COGS gear logo (excludes the wide outer horizontal bar of _entry)
                    Encapsulate(_menu?.Tf);
                    foreach (var l in _logos) Encapsulate(l?.Tf);
                    padding = 1.18f;
                    break;

                case MenuScreen.Select:
                    // Scroll list + Back/Play + header counter + Details/Awards wooden cards
                    // (excludes the tall top vertical pole on uiSelect and the right-hand uiDetailsShaft)
                    Encapsulate(_rig.Find(PSelect + "/uiScrollLevelBase"));
                    Encapsulate(_rig.Find(PSelect + "/uiButtonBackBase"));
                    Encapsulate(_rig.Find(PSelect + "/uiButtonPlayBase"));
                    Encapsulate(_rig.Find(PSelect + "/uiCounterCogsBase"));
                    Encapsulate(_rig.Find(PSelect + "/uiSliderSelectBase"));
                    if (_activeSet >= 0 && _activeSet < _sets.Length && _sets[_activeSet] != null)
                    {
                        Encapsulate(_sets[_activeSet].Text?.Tf);
                        Encapsulate(_sets[_activeSet].AwardsRoot);
                    }
                    padding = 1.22f;
                    break;

                case MenuScreen.Howto:
                case MenuScreen.HowtoP2:
                    Encapsulate(_howtoMenu?.Tf);
                    padding = 1.18f;
                    break;

                case MenuScreen.Options:
                    Encapsulate(_optionsMenu?.Tf);
                    padding = 1.18f;
                    break;

                case MenuScreen.Hud:
                case MenuScreen.Pause:
                    // Frozen initial puzzle bounds + timer/moves/pause tower (excludes outer iris ring)
                    if (hasFrozenPuzzle)
                    {
                        b = frozenPuzzleBounds;
                        any = true;
                    }
                    Encapsulate(_hudTimer?.Tf);
                    Encapsulate(_hudCounter?.Tf);
                    Encapsulate(_hudPause?.Tf);
                    Encapsulate(_hudQuit?.Tf);
                    Encapsulate(_hudClock);
                    padding = 1.15f;
                    break;

                case MenuScreen.Debrief:
                    Encapsulate(_debrief?.Tf);
                    padding = 1.18f;
                    break;

                case MenuScreen.ChallengeSuccess:
                    Encapsulate(_success?.Tf);
                    padding = 1.18f;
                    break;

                case MenuScreen.ChallengeFail:
                    Encapsulate(_fail?.Tf);
                    padding = 1.18f;
                    break;

                default:
                    return false;
            }

            bounds = b;
            return any && b.size.sqrMagnitude > 1e-4f;
        }

        private CogsMechanicalUiRig _rig;
        private CogsAssetLibrary _lib;
        private CogVRGameManager _gm;
        private PuzzleBoard _board;
        private AudioSource _audio;
        private Dictionary<string, CogsUiAnimClip> _clips = new Dictionary<string, CogsUiAnimClip>();

        private readonly List<CogsUiWidget> _widgets = new List<CogsUiWidget>();
        private readonly List<CogsUiKnob> _knobs = new List<CogsUiKnob>();
        private readonly List<(float at, Action action)> _timeline = new List<(float, Action)>();
        private readonly Dictionary<string, List<TextMeshPro>> _texts = new Dictionary<string, List<TextMeshPro>>();

        private CogsUiIris _iris;
        private CogsUiFrame _entry, _menu, _howto, _howtoMenu, _options, _optionsMenu;
        private CogsUiFrame _select, _debrief, _success, _fail;

        /// <summary>
        /// One of the two details + awards card pairs. The original keeps two copies and swaps
        /// them as the selection changes: the old card slides out while the new one slides in.
        /// </summary>
        private sealed class DetailsSet
        {
            public CogsUiFrame Details, Awards;
            public CogsUiWidget Text;
            public Transform DetailsRoot, AwardsRoot;
            public CogsUiCounter PreTime, PreMoves;
            public CogsUiCounter Best;     // challenge cards: best time / moves for the challenge
            public bool Challenge;
            public int Level = -1;
        }
        // Inventor mode and the challenges each have their own pair of cards (the challenge pair
        // shows the challenge's best and a single award cog instead of the award targets).
        private readonly DetailsSet[] _basicSets = new DetailsSet[2];
        private readonly DetailsSet[] _challengeSets = new DetailsSet[2];
        private DetailsSet[] _sets => _mode == CogsGameMode.Basic ? _basicSets : _challengeSets;
        private Transform _clockHand;
        private float _clockTurn;      // 0..1 of the challenge used up, as the hand shows it
        private int _activeSet = -1;   // the set that is in (or coming in), -1 = none
        private CogsUiFrame _hud, _hudUpper, _hudLower, _hudTimer, _hudCounter, _hudDrivewheel;
        private CogsUiWidget _hudPause, _hudPauseButton, _hudQuit, _hudCounterweight;
        private CogsUiWidget _rotDoneOuter, _rotTimeOuter, _rotMovesOuter;
        private Transform _rotDone, _rotTime, _rotMoves, _hudClock;
        private Transform _debriefMesh, _debriefTripleGold, _debriefButtonBase;
        private readonly List<CogsUiFrame> _logos = new List<CogsUiFrame>();
        private CogsUiButton _previewButton;
        private CogsUiKnob _musicKnob, _fxKnob, _knobUp, _knobDown;
        private Collider _sliderCollider;
        private CogsUiScroller _scroller;

        private CogsUiCounter _cntCogs, _cntTime, _cntAwardTime, _cntMoves, _cntAwardMoves, _cntDebriefTime, _cntDebriefMoves;
        private readonly List<CogsUiCounter> _counters = new List<CogsUiCounter>();
        private CogsUiKnob _dialAwardTime, _dialAwardMoves;
        private int _awardTimeLevel, _awardMovesLevel;   // 0 = gold still possible ... 3 = none left
        private float _nextTimeNotify;

        private MenuScreen _screen = MenuScreen.None;
        private CogsGameMode _mode = CogsGameMode.Basic;
        private float _clock;          // ms since Init
        private float _lockedUntil;    // ms; clicks are ignored until then
        private int _selection;
        private int _level = -1;
        private bool _levelEnding;
        private Action _pendingResult;   // debrief waiting for the solved machine's show to finish
        private float _musicVolume = 1f, _fxVolume = 1f;

        private IList<LevelEntry> Levels => _lib != null ? _lib.Levels : null;
        private LevelEntry LevelAt(int i) => Levels != null && i >= 0 && i < Levels.Count ? Levels[i] : null;

        // ================================================================ setup

        public bool Init(CogsMechanicalUiRig rig, CogsAssetLibrary lib, CogVRGameManager gm, PuzzleBoard board)
        {
            _rig = rig;
            _lib = lib;
            _gm = gm;
            _board = board;
            if (_rig == null || !_rig.IsBuilt || _lib == null) return false;

            _clips = CogsUiAnimClip.ParseLibrary(_lib.UiAnimationText);
            if (_clips.Count == 0)
                Debug.LogWarning("[CogVR] Menu animations (ui/assetLibrary.txt) not found; menus will appear without motion. Re-import the Cogs data to extract them.");

            // Keep running while the headset's system menu is open (desktop; Android ignores it).
            Application.runInBackground = true;

            _music = gameObject.AddComponent<AudioSource>();
            _music.loop = true;
            _music.spatialBlend = 0f;
            _music.playOnAwake = false;

            _audio = gameObject.AddComponent<AudioSource>();
            _audio.spatialBlend = 0f;
            _audio.playOnAwake = false;

            // Layout that needs the scene pose (bounds of the scroll sheet) is measured first,
            // while everything is still active and where the original scene put it.
            ExtendMainMenu();   // before anything measures or copies the menu panel
            BuildLabels();
            BuildFrames();
            BuildButtons();
            BuildCounters();
            BuildTuneIndicators();
            BuildSelectList();
            HideStartupPanels();
            FindChallengeLockParts();
            try { CompleteTowerGear(); }
            catch (Exception ex) { Debug.LogWarning("[CogVR] Timer tower gear left as is: " + ex.Message); }
            BuildFaders();
            ShiftHudLeft();

            _musicVolume = PlayerPrefs.GetFloat("CogVR_MusicVolume", 1f);
            _fxVolume = PlayerPrefs.GetFloat("CogVR_FxVolume", 1f);
            ApplyVolumes();
            _musicKnob?.SetNow(VolumeToAngle(_musicVolume));
            _fxKnob?.SetNow(VolumeToAngle(_fxVolume));

            IsRunning = true;
            return true;
        }

        // ---- fading panels in and out as they swing on and off the stage

        private readonly List<CogsUiFader> _faders = new List<CogsUiFader>();

        private void BuildFaders()
        {
            var frames = new List<CogsUiFrame>();
            foreach (var w in _widgets)
                if (w is CogsUiFrame f && f.Tf != null) frames.Add(f);
            var frameSet = new HashSet<Transform>();
            foreach (var f in frames) frameSet.Add(f.Tf);

            var byTf = new Dictionary<Transform, CogsUiFader>();
            foreach (var f in frames)
            {
                var fader = new CogsUiFader(f);
                fader.Collect(frameSet);
                byTf[f.Tf] = fader;
                _faders.Add(fader);
            }
            // Nested panels follow their parent panel's fade.
            foreach (var fader in _faders)
                for (var p = fader.Frame.Tf.parent; p != null; p = p.parent)
                    if (byTf.TryGetValue(p, out var parent)) { fader.Parent = parent; break; }
            // Parents first, so children read this frame's parent alpha.
            _faders.Sort((a, b) => Depth(a.Frame.Tf).CompareTo(Depth(b.Frame.Tf)));
        }

        private static int Depth(Transform t)
        {
            int d = 0;
            for (; t != null; t = t.parent) d++;
            return d;
        }

        // ---- thumbstick scrolling on the puzzle list

        private UnityEngine.InputSystem.InputAction _stickL, _stickR;

        private int StickScrollDirection()
        {
            if (_stickL == null)
            {
                _stickL = new UnityEngine.InputSystem.InputAction("ListStickL", UnityEngine.InputSystem.InputActionType.Value, "<XRController>{LeftHand}/thumbstick");
                _stickR = new UnityEngine.InputSystem.InputAction("ListStickR", UnityEngine.InputSystem.InputActionType.Value, "<XRController>{RightHand}/thumbstick");
                _stickL.Enable();
                _stickR.Enable();
            }
            float y = _stickL.ReadValue<Vector2>().y;
            float yr = _stickR.ReadValue<Vector2>().y;
            if (Mathf.Abs(yr) > Mathf.Abs(y)) y = yr;
            if (y > 0.5f) return -1;    // push up: scroll up the list
            if (y < -0.5f) return 1;
            return 0;
        }

        private void OnDestroy()
        {
            _stickL?.Dispose();
            _stickR?.Dispose();
            _scroller?.Dispose();
        }

        // ---- the half gear at the foot of the timer tower, completed for VR

        private void CompleteTowerGear()
        {
            var node = _rig.Find(PHudLower + "/default");
            var mf = node != null ? node.GetComponent<MeshFilter>() : null;
            // 144 degrees = four teeth of its ten, so the copied teeth line up with the original.
            if (mf != null && !CogsMechanicalUiRig.CompleteRoundPart(mf, 144f))
                Debug.LogWarning("[CogVR] Could not complete the timer tower's base gear.");
        }

        // ---- the timer tower stands a little further left in VR, clear of the puzzle

        private const float HudShiftLeft = 2.6f;   // UI units (x 0.105 = about 27 cm)

        private void ShiftHudLeft()
        {
            var hudBase = _rig.Find("uiFrameHudBase");
            if (hudBase != null) hudBase.localPosition += new Vector3(-HudShiftLeft, 0f, 0f);
        }

        private CogsUiAnimClip Clip(string name)
        {
            return name != null && _clips.TryGetValue(name, out var c) ? c : null;
        }

        private CogsUiFrame Frame(string path, string intro, string extro, bool hideAfterExtro = true)
        {
            var tf = _rig.Find(path);
            if (tf == null) Debug.LogWarning($"[CogVR] Menu part not found: {path}");
            var f = new CogsUiFrame(tf, Clip(intro), Clip(extro), hideAfterExtro);
            _widgets.Add(f);
            return f;
        }

        private CogsUiWidget Part(string path, bool relative = false)
        {
            var tf = _rig.Find(path);
            if (tf == null) Debug.LogWarning($"[CogVR] Menu part not found: {path}");
            var w = new CogsUiWidget(tf, relative);
            _widgets.Add(w);
            return w;
        }

        private void BuildFrames()
        {
            // Iris: eight blades under the Iris node, in name order.
            var irisTf = _rig.Find(PIris);
            var blades = new List<Transform>();
            if (irisTf != null)
            {
                var first = irisTf.Find("iris-blade");
                if (first != null) blades.Add(first);
                for (int i = 1; i < 8; i++)
                {
                    var b = irisTf.Find($"iris-blade ({i})");
                    if (b != null) blades.Add(b);
                }
            }
            _iris = new CogsUiIris(irisTf, blades);

            _entry = Frame(PEntry, "animEntryIntro", "animEntryExtro");
            _menu = Frame(PMenu, "animMenuIntro", "animMenuExtro", hideAfterExtro: false);
            foreach (char c in "COGS")
                _logos.Add(Frame($"{PEntry}/uiLogo{c}Base/uiLogo{c}", $"animLogo{c}Intro", $"animLogo{c}Extro", hideAfterExtro: false));

            _howto = Frame(PHowto, "animHowtoIntro", "animHowtoExtro");
            _howtoMenu = Frame(PHowtoMenu, "animHowtoMenuIntro", "animHowtoMenuExtro", hideAfterExtro: false);
            _options = Frame(POptions, "animHowtoIntro", "animHowtoExtro");
            _optionsMenu = Frame(POptionsMenu, "animHowtoMenuIntro", "animHowtoMenuExtro", hideAfterExtro: false);

            _select = Frame(PSelect, "animSelectIntro", "animSelectExtro");
            for (int i = 0; i < 2; i++)
            {
                string suffix = i == 0 ? "" : "2";
                string details = $"uiFrameDetailsBase{suffix}/uiDetailsShaft";
                string awards = $"uiFrameAwardsBase{suffix}/uiAwards";
                _basicSets[i] = new DetailsSet
                {
                    Details = Frame(details, "animDetailsIntro", "animDetailsExtro"),
                    Text = Part(details + "/uiDetailsTextBase/uiDetails"),
                    Awards = Frame(awards, "animAwardsIntro", "animAwardsExtro"),
                    DetailsRoot = _rig.Find(details),
                    AwardsRoot = _rig.Find(awards),
                };
                string cDetails = $"uiFrameDetailsChallengeBase{suffix}/uiDetailsChallenge";
                string cAwards = $"uiFrameAwardsChallengeBase{suffix}/uiAwardsChallenge";
                _challengeSets[i] = new DetailsSet
                {
                    Challenge = true,
                    Details = Frame(cDetails, "animDetailsIntro", "animDetailsExtro"),
                    Awards = Frame(cAwards, "animAwardsIntro", "animAwardsExtro"),
                    DetailsRoot = _rig.Find(cDetails),
                    AwardsRoot = _rig.Find(cAwards),
                };
            }

            _hud = Frame(PHud, "animUIFrameHudIntro", "animUIFrameHudExtro");
            _hudUpper = Frame(PHudUpper, "animUIFrameHudUpperIntro", "animUIFrameHudUpperExtro", hideAfterExtro: false);
            _hudLower = Frame(PHudLower, "animUIFrameHudLowerIntro", "animUIFrameHudLowerExtro", hideAfterExtro: false);
            _hudTimer = Frame(PHudTimer, "animUIFrameHudTimerIntro", null, hideAfterExtro: false);
            _hudCounter = Frame(PHudCounter, "animUIFrameHudCounterIntro", null, hideAfterExtro: false);
            _hudDrivewheel = Frame(PHud + "/uiFrameHudDrivewheelBase/uiMeshHudDrivewheel", "animUIFrameHudDrivewheelIntro", null, hideAfterExtro: false);
            _hudPause = Part(PHudPause);
            _hudPauseButton = Part(PHudPauseButton);
            _hudQuit = Part(PHudQuit);
            _hudCounterweight = Part(PHudCounterweight);
            _hudClock = _rig.Find(PHudClock);

            _debrief = Frame(PDebrief, "animDebriefIntro", "animDebriefExtro");
            _rotDoneOuter = Part(PDebrief + "/uiRotatorDoneOuterBase/uiRotatorDoneOuter");
            _rotTimeOuter = Part(PDebrief + "/uiRotatorTimeOuterBase/uiRotatorTimeOuter");
            _rotMovesOuter = Part(PDebrief + "/uiRotatorMovesOuterBase/uiRotatorMovesOuter");
            _rotDone = _rig.Find(PDebrief + "/uiRotatorDoneOuterBase/uiRotatorDoneOuter/uiRotatorDoneBase/uiRotator");
            _rotTime = _rig.Find(PDebrief + "/uiRotatorTimeOuterBase/uiRotatorTimeOuter/uiRotatorTimeBase/uiRotator");
            _rotMoves = _rig.Find(PDebrief + "/uiRotatorMovesOuterBase/uiRotatorMovesOuter/uiRotatorMovesBase/uiRotator");
            _debriefMesh = _rig.Find(PDebrief + "/uiMeshDebrief");
            _debriefTripleGold = _rig.Find(PDebrief + "/uiMeshDebriefTripleGold");
            _debriefButtonBase = _rig.Find(PDebrief + "/uiButtonExitDebriefBase");

            _success = Frame(PSuccess, "animDebriefIntro", "animDebriefExtro");
            _fail = Frame(PFail, "animChallengeFailIntro", "animChallengeFailExtro");
        }

        private CogsUiButton Button(string path, Action<Vector3> onClick, float lockMs, params MenuScreen[] screens)
        {
            var tf = _rig.Find(path);
            if (tf == null)
            {
                Debug.LogWarning($"[CogVR] Menu button not found: {path}");
                return null;
            }
            return ButtonAt(tf, onClick, lockMs, screens);
        }

        private CogsUiButton ButtonAt(Transform tf, Action<Vector3> onClick, float lockMs, params MenuScreen[] screens)
        {
            var clickable = _rig.MakeClickable(tf);
            if (clickable != null) clickable.CanInteract = () => CanClick(screens);
            var btn = new CogsUiButton(tf, clickable, Clip("animButtonPush"), Clip("animButtonRelease"));
            _widgets.Add(btn);
            btn.Clicked += point =>
            {
                if (!CanClick(screens)) return;
                btn.AnimatePress();
                Sfx("buttonPress");
                Lock(lockMs);
                onClick(point);
            };
            return btn;
        }

        private CogsUiButton Button(string path, Action onClick, params MenuScreen[] screens)
        {
            return Button(path, _ => onClick(), 900f, screens);
        }

        private CogsUiKnob Knob(string colliderPath, Transform indicator, Action<Vector3> onClick, params MenuScreen[] screens)
        {
            var tf = _rig.Find(colliderPath);
            if (tf == null)
            {
                Debug.LogWarning($"[CogVR] Menu dial not found: {colliderPath}");
                return null;
            }
            var clickable = _rig.MakeClickable(tf);
            if (clickable != null) clickable.CanInteract = () => CanClick(screens);
            var knob = new CogsUiKnob(tf, indicator, clickable);
            _knobs.Add(knob);
            knob.Clicked += point =>
            {
                if (!CanClick(screens)) return;
                Lock(150f);
                onClick(point);
            };
            return knob;
        }

        // ---- the auto-solver: a Solve row (a copy of the Pause row) on the blank plank above Pause

        // Gap between the bottom of the Moves panel and the top of the Solve row (rig units).
        private const float SolveRowGap = 0.06f;
        private static readonly Vector3 SolvePlateSize = new Vector3(1.3f, 0.45f, 0.15f);   // the gold plate, row units
        private CogsUiButton _solveButton;
        private TextMeshPro _solveLabel;

        private void BuildSolveRow()
        {
            var moves = _rig.Find(PHudCounter);
            var pauseRow = _rig.Find(PHudPauseButton);
            var slab = pauseRow != null ? pauseRow.Find("default") : null;
            var pauseButton = pauseRow != null ? pauseRow.Find("uiButtonPauseBase") : null;
            var pauseText = pauseRow != null ? pauseRow.Find("textHudPause") : null;
            if (moves == null || slab == null || pauseButton == null)
            {
                Debug.LogWarning("[CogVR] Solve button not built: HUD parts not found.");
                return;
            }

            // Hangs just under the Moves panel on the timer tower (under the clock that replaces
            // it in the challenges), so it moves with it: centred, front faces flush, top a little
            // below the panel's bottom edge. Parked on the rig itself until then, so no panel's
            // fade claims it; it follows its panel's fade itself (TickSolveRowFade).
            var row = new GameObject("uiMeshHudSolve").transform;
            row.SetParent(_rig.transform, false);
            Bounds slabB = LocalBounds(slab, slab.parent);
            _solvePoseMoves = UnderPanel(LocalBounds(moves.Find("default") ?? moves, moves), slabB);
            if (_hudClock != null) _solvePoseClock = UnderPanel(LocalBounds(_hudClock, _hudClock), slabB);
            _solveRow = row;
            _solveAnchorMoves = moves;
            Instantiate(slab.gameObject, row, false).name = "default";
            var button = Instantiate(pauseButton.gameObject, row, false);
            button.name = "uiButtonSolveBase";
            if (pauseText != null)
            {
                var text = Instantiate(pauseText.gameObject, row, false);
                text.name = "textHudSolve";
                _solveLabel = text.GetComponentInChildren<TextMeshPro>(true);
                if (_solveLabel != null) _solveLabel.text = "Solve";
            }

            var round = button.transform.Find("buttonRound") ?? button.transform;
            // The plate is part of the button too: a box over it, under the button so it shares the
            // button's glow and press.
            Transform plateHit = null;
            if (_solveLabel != null)
            {
                plateHit = new GameObject("plateHit").transform;
                plateHit.SetParent(round, false);
                plateHit.SetPositionAndRotation(_solveLabel.transform.position, row.rotation);
                var box = plateHit.gameObject.AddComponent<BoxCollider>();
                Vector3 ls = plateHit.lossyScale, rs = row.lossyScale;
                box.size = new Vector3(SolvePlateSize.x * Mathf.Abs(rs.x / ls.x), SolvePlateSize.y * Mathf.Abs(rs.y / ls.y), SolvePlateSize.z * Mathf.Abs(rs.z / ls.z));
            }
            _solveButton = ButtonAt(round, _ => ToggleSolver(), 600f, MenuScreen.Hud);
            _solveFade = new CogsUiFadeGroup();
            foreach (var r in row.GetComponentsInChildren<Renderer>(true)) _solveFade.Add(r);
            row.gameObject.SetActive(false);   // until the HUD comes in
        }

        private Transform _solveRow, _solveAnchorMoves;
        private Vector3 _solvePoseMoves, _solvePoseClock;
        private CogsUiFadeGroup _solveFade;
        private CogsUiFader _solveFader;

        private static Vector3 UnderPanel(Bounds panel, Bounds slab) => new Vector3(
            panel.center.x - slab.center.x,
            panel.min.y - SolveRowGap - slab.max.y,
            panel.min.z - slab.min.z);

        /// <summary>Hangs the Solve row under the Moves panel, or under the clock in the challenges.</summary>
        private void AttachSolveRow(bool basic)
        {
            if (_solveRow == null) return;
            Transform anchor = basic || _hudClock == null ? _solveAnchorMoves : _hudClock;
            _solveRow.SetParent(anchor, false);
            _solveRow.localPosition = anchor == _hudClock ? _solvePoseClock : _solvePoseMoves;
            _solveRow.localRotation = Quaternion.identity;
            _solveRow.localScale = Vector3.one;
            _solveRow.gameObject.SetActive(_gm == null || _gm.ShowSolveButton);
            // Fade with the nearest panel above it.
            _solveFader = null;
            int best = -1;
            foreach (var f in _faders)
            {
                if (f.Frame.Tf == null || !anchor.IsChildOf(f.Frame.Tf)) continue;
                int d = Depth(f.Frame.Tf);
                if (d > best) { best = d; _solveFader = f; }
            }
        }

        private void TickSolveRowFade()
        {
            if (_solveFade != null && _solveRow != null && _solveRow.gameObject.activeInHierarchy)
                _solveFade.SetAlpha(_solveFader != null ? _solveFader.Alpha : 1f);
        }

        /// <summary>Bounds of a part's meshes in another transform's space (pose independent).</summary>
        private static Bounds LocalBounds(Transform part, Transform space)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = new Vector3((c & 1) == 0 ? mb.min.x : mb.max.x, (c & 2) == 0 ? mb.min.y : mb.max.y, (c & 4) == 0 ? mb.min.z : mb.max.z);
                    var p = space.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        /// <summary>Starts the built-in solver on the current board, or stops it if it is running.</summary>
        private void ToggleSolver()
        {
            if (_board == null || _board.IsSolved || _board.IsGeneratingScramble) return;
            if (_board.IsAutoSolving) _board.StopAutoSolver();
            else _board.SolvePuzzleForTesting();
        }

        private void UpdateSolveLabel()
        {
            if (_solveLabel == null || _board == null) return;
            SetText(_solveLabel, _board.IsAutoSolving ? "Stop" : "Solve");
        }

        private void BuildButtons()
        {
            BuildSolveRow();   // first, so its copies are made before the originals get their colliders and glow
            // Main menu (front of the menu plate)
            Button(PMenu + "/uiButtonStartBase/buttonRound start", OnStart, MenuScreen.Intro);
            Button(PMenu + "/uiButtonChallengeBase/buttonRound challenge", OnChallenge, MenuScreen.Intro);
            // The Generate Puzzle button is a copy made at runtime, so it isn't in the rig's path table.
            var generate = _generateRow != null ? _generateRow.Find("buttonRound generate") : null;
            if (generate != null)
                ButtonAt(generate, _ => OnGenerate(), 900f, MenuScreen.Intro);
            Button(PMenu + "/uiButtonHowToBase/buttonRound howto", OnHowto, MenuScreen.Intro);
            Button(PMenu + "/uiButtonOptionsBase/buttonRound options", OnOptions, MenuScreen.Intro);
            Button(PMenu + "/uiButtonQuitBase/buttonRound quit", OnQuit, MenuScreen.Intro);
            // Challenge choices (back of the menu plate)
            Button(PMenu + "/uiButtonChallengeBackBase/buttonRound", OnChallengeBack, MenuScreen.Challenge);
            Button(PMenu + "/uiButtonChallengeTimeBase/buttonRound", () => OnChallengeMode(CogsGameMode.Time), MenuScreen.Challenge);
            Button(PMenu + "/uiButtonChallengeMovesBase/buttonRound", () => OnChallengeMode(CogsGameMode.Moves), MenuScreen.Challenge);

            // How to play
            Button(PHowtoMenu + "/uiButtonHowtoBack/buttonRound", OnHowtoBack, MenuScreen.Howto);
            Button(PHowtoMenu + "/uiButtonHowtoNext/buttonRound", OnHowtoNext, MenuScreen.Howto);
            Button(PHowtoMenu + "/uiButtonHowtoBackP2/buttonRound", OnHowtoBack, MenuScreen.HowtoP2);
            Button(PHowtoMenu + "/uiButtonHowtoNextP2/buttonRound", OnHowtoUnflip, MenuScreen.HowtoP2);

            // Options
            Button(POptionsMenu + "/uiButtonOptionsBack/buttonRound", OnOptionsBack, MenuScreen.Options);
            _musicKnob = Knob(POptionsMenu + "/uiDialVolumeMusicBase", _rig.Find(POptionsMenu + "/uiDialVolumeMusicBase/uiDialVolumeMusic"),
                p => OnVolumeDial(_musicKnob, p, music: true), MenuScreen.Options);
            _fxKnob = Knob(POptionsMenu + "/uiDialVolumeFXBase", _rig.Find(POptionsMenu + "/uiDialVolumeFXBase/uiDialVolumeFX"),
                p => OnVolumeDial(_fxKnob, p, music: false), MenuScreen.Options);

            // Puzzle select
            Button(PSelect + "/uiButtonBackBase/buttonRound", OnSelectBack, MenuScreen.Select);
            Button(PSelect + "/uiButtonPlayBase/buttonRound", OnSelectPlay, MenuScreen.Select);
            var upTf = _rig.Find(PSelect + "/uiKnobSelectUpBase/scroller-knob");
            var downTf = _rig.Find(PSelect + "/uiKnobSelectDownBase/scroller-knob");
            _knobUp = Knob(PSelect + "/uiKnobSelectUpBase/scroller-knob", upTf, _ => _scroller?.Nudge(-1), MenuScreen.Select);
            _knobDown = Knob(PSelect + "/uiKnobSelectDownBase/scroller-knob", downTf, _ => _scroller?.Nudge(+1), MenuScreen.Select);
            var sliderTf = _rig.Find(PSelect + "/uiSliderSelectBase");
            if (sliderTf != null)
            {
                var sliderBtn = _rig.MakeClickable(sliderTf);
                sliderBtn.CanInteract = () => CanClick(MenuScreen.Select);
                _sliderCollider = sliderTf.GetComponent<Collider>();
                sliderBtn.BindAt(p => { if (CanClick(MenuScreen.Select)) { Lock(150f); OnSliderClicked(p); } });
            }

            // Details card: flip between the overview and the award targets (both copies)
            for (int i = 0; i < 2; i++)
            {
                var set = _basicSets[i];
                string text = (i == 0 ? "uiFrameDetailsBase" : "uiFrameDetailsBase2") + "/uiDetailsShaft/uiDetailsTextBase/uiDetails";
                Button(text + "/uiButtonAwardsTargetBase/buttonRound", () =>
                {
                    set.Text.Play(Clip("animChallengeIntro"));
                    Sfx("frameFlip");
                }, MenuScreen.Select, MenuScreen.Pause);
                Button(text + "/uiButtonOverviewBase/buttonRound", () =>
                {
                    set.Text.Play(Clip("animChallengeExtro"));
                    Sfx("frameFlip");
                }, MenuScreen.Select, MenuScreen.Pause);
            }

            // HUD
            Button(PHudPauseButton + "/uiButtonPauseBase/buttonRound", OnPause, MenuScreen.Hud);
            Button(PHudPauseButton + "/uiButtonUnpauseBase/buttonRound", OnUnpause, MenuScreen.Pause);
            Button(PHudQuit + "/uiButtonRetryBase/buttonRound", OnRetry, MenuScreen.Pause, MenuScreen.Hud);
            Button(PHudQuit + "/uiButtonEndLevelBase/buttonRound", OnEndLevel, MenuScreen.Pause, MenuScreen.Hud);
            _previewButton = Button(PHudQuit + "/uiButtonPreviewBase/buttonRound", _ =>
            {
                if (_board != null) _board.PlayTargetTuneSample();
            }, 300f, MenuScreen.Hud, MenuScreen.Pause);

            // Debrief and challenge results
            Button(PDebrief + "/uiButtonExitDebriefBase/buttonRound", () => OnExitResult(_debrief, nextLevel: true), MenuScreen.Debrief);
            Button(PSuccess + "/uiButtonChallengeDone/buttonRound", () => OnExitResult(_success, nextLevel: true), MenuScreen.ChallengeSuccess);
            Button(PFail + "/uiButtonChallengeFailBack/buttonRound", () => OnExitResult(_fail, nextLevel: false), MenuScreen.ChallengeFail);
            Button(PFail + "/uiButtonChallengeFailRetry/buttonRound", OnFailRetry, MenuScreen.ChallengeFail);
        }

        // ---------------------------------------------------------------- text

        private void BuildLabels()
        {
            if (_rig.UiRoot == null) return;
            try
            {
                _noteSprite = BuildNoteSprite(_lib.FindTexture("font18black"));
            }
            catch (Exception ex)
            {
                // Only a nicety: never let it stop the menu from being built.
                _noteSprite = null;
                Debug.LogWarning("[CogVR] Note glyph not available: " + ex.Message);
            }
            // The original's own lettering, from the player's Cogs data (null keeps the default font).
            var plateFont = CogVRFonts.Get(PlateFontName);
            var bodyFont = CogVRFonts.Get(BodyFontName);
            foreach (var tf in _rig.UiRoot.GetComponentsInChildren<Transform>(true))
            {
                string n = tf.name;
                bool known = LabelKeys.TryGetValue(n, out string key);
                bool dynamic = n == "TextLabel" || n == "TextDetails" || n == "TextPregameTime" || n == "TextPregameMoves";
                if (!known && !dynamic) continue;

                var tmp = MakeText(tf, known ? Str(key) : string.Empty, LabelSize(n), LabelColor(n),
                    n.StartsWith("TextPregame", StringComparison.Ordinal) ? VerticalAlignmentOptions.Top : VerticalAlignmentOptions.Middle,
                    font: IsBodyText(n) ? bodyFont : plateFont);
                if (LabelMargins.TryGetValue(n, out Vector4 margin))
                {
                    // The original font's old-style figures sit at lowercase height, so a column of
                    // times or moves reads low on its plaques: raise it a little (a share of a line).
                    var used = IsBodyText(n) ? bodyFont : plateFont;
                    if (used != null && n.StartsWith("TextPregame", StringComparison.Ordinal))
                    {
                        var face = used.faceInfo;
                        float size = LabelSize(n);
                        float pitch = size * 0.1f * face.lineHeight / Mathf.Max(1f, face.pointSize) * face.scale
                                      + size * 0.001f * OriginalFontLineSpacing[n];
                        margin.y -= PregameFigureRaise * pitch;
                    }
                    // Plate labels (one line, ~2.2 top/bottom margins) get a little extra room at
                    // the sides so shrunken text clears the rivets.
                    if (margin.y > 2f && margin.w > 2f) { margin.x += PlateRivetClearance; margin.z += PlateRivetClearance; }
                    tmp.margin = margin;
                }
                bool originalFont = (IsBodyText(n) ? bodyFont : plateFont) != null;
                if (originalFont && OriginalFontLineSpacing.TryGetValue(n, out float orig)) tmp.lineSpacing = orig;
                else if (LabelLineSpacing.TryGetValue(n, out float spacing)) tmp.lineSpacing = spacing;
                if (!_texts.TryGetValue(n, out var list)) _texts[n] = list = new List<TextMeshPro>();
                list.Add(tmp);
            }
        }

        // ---- the musical note: the original text font draws it for "_" (preview hints, help pages)

        private static TMP_SpriteAsset _noteSprite;
        // Where the note sits in font18black (the original font's "_" cell, top-left origin).
        private static readonly RectInt NoteGlyphRect = new RectInt(916, 398, 46, 52);

        /// <summary>Text as the original draws it: "_" becomes the note glyph.</summary>
        private static string Glyphs(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return _noteSprite != null && text.IndexOf('_') >= 0 ? text.Replace("_", "<sprite=0>") : text;
        }

        /// <summary>Cuts the note out of the font sheet into a one-glyph TextMeshPro sprite asset.</summary>
        private static TMP_SpriteAsset BuildNoteSprite(Texture fontSheet)
        {
            if (fontSheet == null) return null;
            // TextMeshPro's sprite shader if the build has it, else our own unlit one (always included).
            var shader = Shader.Find("TextMeshPro/Sprite");
            bool ownShader = shader == null;
            if (ownShader) shader = Shader.Find("CogVR/Unlit");
            if (shader == null) return null;
            int w = NoteGlyphRect.width, h = NoteGlyphRect.height;
            // Imported sheets are stored upside down, so read the cell flipped back the right way up.
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var scale = new Vector2((float)w / fontSheet.width, -(float)h / fontSheet.height);
            var offset = new Vector2((float)NoteGlyphRect.x / fontSheet.width, (float)(NoteGlyphRect.y + h) / fontSheet.height);
            Graphics.Blit(fontSheet, rt, scale, offset);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "CogVR_NoteGlyph", wrapMode = TextureWrapMode.Clamp };
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply(false, true);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            var asset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
            asset.name = "CogVR_Note";
            asset.spriteSheet = tex;
            // A sprite asset with a material but no version is taken for a legacy one and "upgraded",
            // which wipes the tables below and then fails; mark it current first.
            typeof(TMP_SpriteAsset).GetField("m_Version", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(asset, "1.1.0");
            var glyph = new TMP_SpriteGlyph(0, new UnityEngine.TextCore.GlyphMetrics(w, h, 0f, h * 0.82f, w * 1.05f),
                new UnityEngine.TextCore.GlyphRect(0, 0, w, h), 1f, 0);
            asset.spriteGlyphTable.Add(glyph);
            asset.spriteCharacterTable.Add(new TMP_SpriteCharacter(0xE000, glyph) { name = "note" });
            asset.UpdateLookupTables();

            var mat = new Material(shader) { name = "CogVR_NoteSprite" };
            mat.mainTexture = tex;
            if (ownShader)
            {
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f);
                mat.color = Color.black;
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            asset.material = mat;
            return asset;
        }

        /// <summary>
        /// The original's ink colours are gamma values; vertex colours aren't converted in a
        /// linear-space project, so convert them here or the ink comes out washed out.
        /// </summary>
        private static Color Ink(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;

        private const string PlateFontName = "MARYJSC";   // Mary Jane Small Caps: plates and buttons
        private const string BodyFontName = "MARYJ_";     // Mary Jane Antique: the longer texts

        /// <summary>Running text (How to Play pages, puzzle descriptions, pre-game lines) rather than a plate label.</summary>
        private static bool IsBodyText(string n) =>
            (n.StartsWith("TextHowto", StringComparison.Ordinal) && n.Length == 10 && char.IsDigit(n[9])) ||
            n.StartsWith("TextDescription", StringComparison.Ordinal) || n == "TextDetails" ||
            n.StartsWith("TextPregame", StringComparison.Ordinal);

        private static float LabelSize(string n)
        {
            if (n.StartsWith("TextHowto", StringComparison.Ordinal) && n.Length == 10 && char.IsDigit(n[9])) return 2f;
            if (n.StartsWith("TextDescription", StringComparison.Ordinal) || n == "TextDetails") return 2.3f;
            if (n == "textHowtoRetry" || n == "textHowtoQuit") return 1.87f;
            if (n == "textHowtoPause") return 2.12f;
            return 3.2f;
        }

        private static Color LabelColor(string n)
        {
            if (n.StartsWith("TextHowto", StringComparison.Ordinal) && n.Length == 10 && char.IsDigit(n[9])) return InkBlack;
            if (n.StartsWith("TextDescription", StringComparison.Ordinal) || n == "TextDetails") return InkBlack;
            if (n.StartsWith("TextPregame", StringComparison.Ordinal)) return InkDark;
            return InkBrown;
        }

        /// <summary>Adds a TextMeshPro to a text node (or a child if the node has a mesh), keeping its pose.</summary>
        private static TextMeshPro MakeText(Transform node, string text, float size, Color color,
            VerticalAlignmentOptions vAlign = VerticalAlignmentOptions.Middle, Vector2? rectSize = null, TMP_FontAsset font = null)
        {
            GameObject host = node.gameObject;
            if (host.GetComponent<MeshFilter>() != null || host.GetComponent<MeshRenderer>() != null)
            {
                host = new GameObject("CogVR_Text");
                host.transform.SetParent(node, false);
            }

            Vector3 lp = host.transform.localPosition;
            Quaternion lr = host.transform.localRotation;
            Vector3 ls = host.transform.localScale;
            var tmp = host.AddComponent<TextMeshPro>();
            host.transform.localPosition = lp;
            host.transform.localRotation = lr;
            host.transform.localScale = ls;

            if (font != null) tmp.font = font;
            tmp.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            tmp.rectTransform.sizeDelta = rectSize ?? new Vector2(20f, 5f);
            tmp.enableWordWrapping = false;
            tmp.horizontalAlignment = HorizontalAlignmentOptions.Center;
            tmp.verticalAlignment = vAlign;
            tmp.fontSize = size;
            // Shrink to fit the plate if a word is longer than the original font allowed for
            // (never larger than the original size).
            tmp.enableAutoSizing = true;
            tmp.fontSizeMax = size;
            tmp.fontSizeMin = size * 0.45f;
            tmp.color = Ink(color);
            if (_noteSprite != null) tmp.spriteAsset = _noteSprite;
            tmp.text = Glyphs(text);
            return tmp;
        }

        /// <summary>Swaps a part's materials for unlit copies (same texture and tiling, full brightness).</summary>
        private static void MakeUnlit(Transform node, bool transparent)
        {
            Shader unlit = Shader.Find("CogVR/Unlit");
            if (node == null || unlit == null) return;
            foreach (var r in node.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var m = src[i];
                    if (m == null) continue;
                    var u = new Material(unlit) { name = m.name + "_Unlit" };
                    string prop = m.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
                    if (m.HasProperty(prop))
                    {
                        u.mainTexture = m.GetTexture(prop);
                        u.mainTextureScale = m.GetTextureScale(prop);
                        u.mainTextureOffset = m.GetTextureOffset(prop);
                    }
                    Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                    u.SetColor("_Color", new Color(c.r * 0.95f, c.g * 0.95f, c.b * 0.95f, c.a));
                    if (transparent)
                    {
                        u.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        u.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        u.SetFloat("_ZWrite", 0f);
                        u.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    }
                    dst[i] = u;
                }
                r.sharedMaterials = dst;
            }
        }

        private CogsUiCounter Counter(string path, int digits, bool timer, bool rapid, Mesh mesh, Material template, Vector3 meshScale)
        {
            var c = new CogsUiCounter(_rig.Find(path), digits, timer, rapid, mesh, template, meshScale);
            if (c.IsValid) _counters.Add(c);
            else Debug.LogWarning($"[CogVR] Counter not built: {path}");
            return c;
        }

        /// <summary>Rolling-digit counters, built from the original counterDigitPrefab's mesh and material.</summary>
        private void BuildCounters()
        {
            var info = _lib.FindPrefabInfo("counterDigitPrefab");
            Mesh mesh = info != null ? _lib.FindMesh(info.MeshName) : null;
            Texture2D tex = _lib.FindTexture(info != null && !string.IsNullOrEmpty(info.BaseTexName) ? info.BaseTexName : "counter", "counter");
            Material template = null;
            if (mesh != null && tex != null)
            {
                // Unlit, so the white digits read clearly wherever the HUD sits and on Quest
                // builds (no reliance on emission or other optional lighting variants).
                Shader unlit = Shader.Find("CogVR/Unlit");
                if (unlit != null)
                {
                    template = new Material(unlit) { name = "CogVR_CounterDigit" };
                    template.mainTexture = tex;
                    template.SetColor("_Color", new Color(0.92f, 0.92f, 0.92f, 1f));
                }
                else
                {
                    Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    template = new Material(lit) { name = "CogVR_CounterDigit" };
                    template.mainTexture = tex;
                    if (template.HasProperty("_BaseMap")) template.SetTexture("_BaseMap", tex);
                }
                // The strip is tiny (64x256) and each drum shows a small slice: sample it sharply.
                tex.mipMapBias = -1.5f;
                tex.anisoLevel = 8;
            }
            else
            {
                Debug.LogWarning("[CogVR] Counter digit mesh/texture not found in the imported data; counters stay empty.");
            }
            // The prefab mirrors its drum on X.
            var meshScale = new Vector3(-1f, 1f, 1f);

            _cntCogs = Counter(PSelect + "/uiCounterCogsBase/counter", 4, false, false, mesh, template, meshScale);
            for (int i = 0; i < 2; i++)
            {
                string text = (i == 0 ? "uiFrameDetailsBase" : "uiFrameDetailsBase2") + "/uiDetailsShaft/uiDetailsTextBase/uiDetails";
                _challengeSets[i].Best = Counter((i == 0 ? "uiFrameAwardsChallengeBase" : "uiFrameAwardsChallengeBase2") +
                    "/uiAwardsChallenge/uiCounterDetailsChallengeBase/counter", 2, false, false, mesh, template, meshScale);
                _basicSets[i].PreTime = Counter(text + "/uiCounterPregameTimeBase/counter", 4, true, false, mesh, template, meshScale);
                _basicSets[i].PreMoves = Counter(text + "/uiCounterPregameMovesBase/counter", 3, false, false, mesh, template, meshScale);
            }
            _cntTime = Counter(PHudTimer + "/uiCounterTimeBase/counter", 4, true, false, mesh, template, meshScale);
            _cntAwardTime = Counter(PHudTimer + "/uiCounterAwardTimeBase/counter", 4, true, true, mesh, template, meshScale);
            _cntMoves = Counter(PHudCounter + "/uiCounterMovesBase/counter", 3, false, false, mesh, template, meshScale);
            _cntAwardMoves = Counter(PHudCounter + "/uiCounterAwardMovesBase/counter", 3, false, true, mesh, template, meshScale);
            _cntDebriefTime = Counter(PDebrief + "/uiCounterDebriefTimeBase/counter", 4, true, false, mesh, template, meshScale);
            _cntDebriefMoves = Counter(PDebrief + "/uiCounterDebriefMovesBase/counter", 3, false, false, mesh, template, meshScale);

            var timeDial = _rig.Find(PHudTimer + "/uiKnobAwardTimeCogBase/counter-moves-dial");
            var movesDial = _rig.Find(PHudCounter + "/uiKnobAwardMovesCogBase/counter-moves-dial");
            if (timeDial != null) { _dialAwardTime = new CogsUiKnob(timeDial, timeDial, null); _knobs.Add(_dialAwardTime); }
            if (movesDial != null) { _dialAwardMoves = new CogsUiKnob(movesDial, movesDial, null); _knobs.Add(_dialAwardMoves); }
            // Light the award dials like the digits, so the gold/silver/bronze change reads clearly.
            MakeUnlit(timeDial, transparent: true);
            MakeUnlit(movesDial, transparent: true);

            _clockHand = _hudClock != null ? _hudClock.Find("UIClockChallengeBase/clockHand") : null;
        }

        private string Str(string key)
        {
            string s = _lib != null ? _lib.GetLibraryString(key) : null;
            if (string.IsNullOrEmpty(s) && key != null) FallbackText.TryGetValue(key, out s);
            return s ?? string.Empty;
        }

        /// <summary>Sets the text of the named labels that sit under one card.</summary>
        private void SetTextsIn(Transform root, string objectName, string text)
        {
            if (root == null || !_texts.TryGetValue(objectName, out var list)) return;
            foreach (var t in list)
                if (t != null && t.transform.IsChildOf(root)) t.text = Glyphs(text);
        }

        private void SetTexts(string objectName, string text)
        {
            if (!_texts.TryGetValue(objectName, out var list)) return;
            foreach (var t in list) if (t != null) t.text = Glyphs(text);
        }

        private static void SetText(TextMeshPro t, string text)
        {
            text = Glyphs(text);
            if (t != null && t.text != text) t.text = text;
        }

        private static string FormatTime(float seconds)
        {
            if (seconds < 0f) return "--:--";
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60}:{s % 60:00}";
        }

        // ---------------------------------------------------------------- puzzle list (stand-in for the scroll sheet)

        private void BuildSelectList()
        {
            var selectTf = _rig.Find(PSelect);
            var textSheet = _rig.Find(PSelect + "/uiScrollLevelTextBase/scrollSheet01");
            var sheet = _rig.Find(PSelect + "/uiScrollLevelBase/scrollSheet01");
            if (selectTf == null || (textSheet == null && sheet == null)) return;

            Renderer background = sheet != null ? sheet.GetComponentInChildren<Renderer>(true) : null;
            _scroller = new CogsUiScroller(selectTf, _rig.transform, _rig.RigScale, textSheet ?? sheet, background,
                _rig.Find(PSelect + "/uiSliderSelectBase/scroller-slider"), _knobUp, _knobDown,
                _lib.FindTexture("font18black"), _lib.FindTexture("fontSymbols"), _lib.SymbolFontMetricsText,
                Ink(new Color(0.24f, 0.16f, 0.07f, 1f)), Ink(Color.black));
            if (!_scroller.IsValid) { _scroller = null; return; }

            var quad = _scroller.ClickCollider;
            if (quad != null)
            {
                var btn = _rig.MakeClickable(quad.transform);
                btn.BindAt(p => { if (CanClick(MenuScreen.Select)) { Lock(120f); _scroller.ClickAt(p); } });
            }
            _scroller.LineClicked += line => { if (line != _selection) Select(line); };
        }

        private bool IsLocked(int index)
        {
            var e = LevelAt(index);
            if (e == null) return true;
            if (_mode == CogsGameMode.Basic) return !CogsProgress.IsDone(e) && CogsProgress.TotalAwards(Levels) < e.StarsRequired;
            return !CogsProgress.IsDone(e);
        }

        /// <summary>
        /// Award symbols for a line, as characters of the symbol font: C done; D/E/F time
        /// bronze/silver/gold; G/H/I moves; J lock (+ cogs needed); K challenge won.
        /// </summary>
        private string SymbolsFor(int index)
        {
            var e = LevelAt(index);
            if (e == null) return string.Empty;
            if (_mode == CogsGameMode.Basic)
            {
                if (IsLocked(index)) return "J" + e.StarsRequired;
                if (CogsProgress.IsMasterMechanic(e)) return " K ";
                char done = CogsProgress.IsDone(e) ? 'C' : ' ';
                int t = CogsProgress.TimeScore(e, CogsProgress.BestTime(e));
                int m = CogsProgress.MovesScore(e, CogsProgress.BestMoves(e));
                char tc = t == 3 ? 'F' : t == 2 ? 'E' : t == 1 ? 'D' : ' ';
                char mc = m == 3 ? 'I' : m == 2 ? 'H' : m == 1 ? 'G' : ' ';
                return new string(new[] { done, tc, mc });
            }
            if (CogsProgress.ChallengeBest(e, _mode) >= 0) return " K ";
            return IsLocked(index) ? " J " : string.Empty;
        }

        private void RefreshList()
        {
            if (_scroller == null || Levels == null || Levels.Count == 0) return;
            int count = Levels.Count;
            _selection = Mathf.Clamp(_selection, 0, count - 1);
            var titles = new string[count];
            var syms = new string[count];
            for (int i = 0; i < count; i++)
            {
                titles[i] = Levels[i].Title;
                syms[i] = SymbolsFor(i);
            }
            _scroller.SetLines(titles, syms);
            _scroller.Select(_selection);
        }

        private void Select(int index)
        {
            _selection = index;
            Sfx("slide01", 0.5f);
            _scroller?.Select(_selection);
            ShowDetails(_selection);
        }

        // ---- awards card: three award cogs and the ten-star meter

        private static readonly Color AwardGold = new Color(0.85f, 0.70f, 0.25f, 1f);
        private static readonly Color AwardSilver = new Color(0.75f, 0.75f, 0.75f, 1f);
        private static readonly Color AwardBronze = new Color(0.50f, 0.30f, 0.15f, 1f);
        private MaterialPropertyBlock _awardBlock;

        private static Transform AwardPart(DetailsSet set, string name) => set.AwardsRoot != null ? set.AwardsRoot.Find(name) : null;

        private void SetAward(Transform node, int score)
        {
            if (node == null) return;
            node.gameObject.SetActive(score > 0);
            if (score <= 0) return;
            if (_awardBlock == null) _awardBlock = new MaterialPropertyBlock();
            // Material colours are given in gamma space and Unity converts them itself (unlike
            // TextMeshPro vertex colours), so no Ink() here: that made gold look like bronze.
            Color c = score >= 3 ? AwardGold : score == 2 ? AwardSilver : AwardBronze;
            foreach (var r in node.GetComponentsInChildren<Renderer>(true))
            {
                r.GetPropertyBlock(_awardBlock);
                _awardBlock.SetColor("_BaseColor", c);
                _awardBlock.SetColor("_Color", c);
                r.SetPropertyBlock(_awardBlock);
            }
        }

        /// <summary>
        /// Shows what this level has earned: the finished cog, the time and moves cogs in
        /// bronze/silver/gold, and one star per point (empty if nothing has been earned yet).
        /// </summary>
        private void UpdateAwardsPanel(DetailsSet set, LevelEntry e)
        {
            int stars;
            if (!set.Challenge)
            {
                bool done = CogsProgress.IsDone(e);
                SetAward(AwardPart(set, "award done"), done ? 3 : 0);
                SetAward(AwardPart(set, "award time"), done ? CogsProgress.TimeScore(e, CogsProgress.BestTime(e)) : 0);
                SetAward(AwardPart(set, "award moves"), done ? CogsProgress.MovesScore(e, CogsProgress.BestMoves(e)) : 0);
                // Generated puzzles earn the award cogs but no stars (stars unlock levels).
                stars = e != null && e.IsGenerated ? 0 : CogsProgress.StarCount(e);
            }
            else
            {
                // Challenge card: the challenge's best, and once won its gold cog and three stars.
                int best = CogsProgress.ChallengeBest(e, _mode);
                bool won = best >= 0;
                SetAward(AwardPart(set, "award time"), won && _mode == CogsGameMode.Time ? 3 : 0);
                SetAward(AwardPart(set, "award moves"), won && _mode == CogsGameMode.Moves ? 3 : 0);
                set.Best?.Set(won ? best : -1);
                set.Best?.Rollback(4.5f);
                stars = won && (e == null || !e.IsGenerated) ? 3 : 0;
            }
            for (int i = 0; i < 10; i++)
            {
                var star = AwardPart(set, $"star {i}");
                if (star != null) star.gameObject.SetActive(i < stars);
            }
        }

        private void OnSliderClicked(Vector3 point)
        {
            if (_sliderCollider == null || _scroller == null) return;
            Bounds b = _sliderCollider.bounds;
            _scroller.SliderTo(Mathf.InverseLerp(b.max.y, b.min.y, point.y));
        }

        private void FillDetails(DetailsSet set, int index)
        {
            var e = LevelAt(index);
            if (e == null || set == null) return;
            set.Level = index;
            SetTextsIn(set.DetailsRoot, "TextLabel", e.Title);
            SetTextsIn(set.DetailsRoot, "TextDetails", e.HintText);
            // Award targets (gold / silver / bronze) beside the best-so-far counters.
            SetTextsIn(set.DetailsRoot, "TextPregameTime", $"{FormatTime(e.TimeGold)}\n{FormatTime(e.TimeSilver)}\n{FormatTime(e.TimeBronze)}");
            SetTextsIn(set.DetailsRoot, "TextPregameMoves", $"{e.MoveGold}\n{e.MoveSilver}\n{e.MoveBronze}");
            float bestTime = CogsProgress.BestTime(e);
            set.PreTime?.Set(bestTime >= 0f ? Mathf.RoundToInt(bestTime) : -1);
            set.PreTime?.Rollback(4.5f);
            set.PreMoves?.Set(CogsProgress.BestMoves(e));
            set.PreMoves?.Rollback(5f);
            UpdateAwardsPanel(set, e);
        }

        // ---------------------------------------------------------------- start-up

        private void HideStartupPanels()
        {
            foreach (string b in UnusedBases)
            {
                var tf = _rig.Find(b);
                if (tf != null) tf.gameObject.SetActive(false);
            }

            foreach (var f in new[] { _howto, _options, _select, _hud, _debrief, _success, _fail })
                f?.HideNow();
            foreach (var set in AllSets)
            {
                set.Details.HideNow();
                set.Awards.HideNow();
            }
            if (_hudClock != null) _hudClock.gameObject.SetActive(false);
            if (_debriefTripleGold != null) _debriefTripleGold.gameObject.SetActive(false);
            SetTextsActive("textDebriefMasterMechanic", false);
        }

        private void SetTextsActive(string objectName, bool active)
        {
            if (!_texts.TryGetValue(objectName, out var list)) return;
            foreach (var t in list) if (t != null) t.gameObject.SetActive(active);
        }

        /// <summary>First appearance of the main menu, with the long swing-in.</summary>
        public void StartMenu()
        {
            if (!IsRunning) return;
            _timeline.Clear();
            _mode = CogsGameMode.Basic;
            _menu.IntroClip = Clip("animMenuIntro");
            _menu.ExtroClip = Clip("animMenuExtro");
            _iris.Pause();
            _entry.Intro(force: true, clipOverride: Clip("animEntryFirstIntro"));
            _menu.Intro(force: true, clipOverride: Clip("animMenuFirstIntro"));
            foreach (var l in _logos) l.Intro(force: true);
            Sfx("titleFrameIntro");
            UpdateChallengeLock();
            _screen = MenuScreen.Intro;
            Lock(1200f);
        }

        // ================================================================ main menu

        /// <summary>
        /// The challenge button shows a padlock until the player has earned some cogs, like the
        /// original (which swaps the locked button material for the plain round one).
        /// </summary>
        private void UpdateChallengeLock()
        {
            if (_challengeButtonRenderer == null || _plainButtonMaterials == null) return;
            if (_lockedButtonMaterials == null) _lockedButtonMaterials = _challengeButtonRenderer.sharedMaterials;
            bool locked = CogsProgress.TotalAwards(Levels) == 0;
            _challengeButtonRenderer.sharedMaterials = locked ? _lockedButtonMaterials : _plainButtonMaterials;
        }

        private Renderer _challengeButtonRenderer;
        private Material[] _lockedButtonMaterials, _plainButtonMaterials;

        private void FindChallengeLockParts()
        {
            var challenge = _rig.Find(PMenu + "/uiButtonChallengeBase/buttonRound challenge");
            var start = _rig.Find(PMenu + "/uiButtonStartBase/buttonRound start");
            _challengeButtonRenderer = challenge != null ? challenge.GetComponentInChildren<MeshRenderer>(true) : null;
            var plain = start != null ? start.GetComponentInChildren<MeshRenderer>(true) : null;
            if (plain != null) _plainButtonMaterials = plain.sharedMaterials;
            // Generate Puzzle is a copy of the Challenge button, padlock material and all: it is
            // never locked (it just shakes when nothing has been solved yet).
            var generate = _generateRow != null ? _generateRow.GetComponentInChildren<MeshRenderer>(true) : null;
            if (generate != null && _plainButtonMaterials != null) generate.sharedMaterials = _plainButtonMaterials;
        }

        private void MainMenuIntro()
        {
            UpdateChallengeLock();
            _entry.Intro();
            _menu.Intro();
            foreach (var l in _logos) l.Intro(force: true);
            Sfx("titleFrameIntro");
        }

        private void MainMenuExtro()
        {
            Sfx("titleFrameExtro");
            _entry.Extro();
            _menu.Extro();
            foreach (var l in _logos) l.Extro();
        }

        private void OnStart()
        {
            At(100, MainMenuExtro);
            At(800, () => EnterSelect(CogsGameMode.Basic));
        }

        private void OnChallenge()
        {
            At(100, () =>
            {
                if (CogsProgress.TotalAwards(Levels) == 0)
                {
                    _menu.Play(Clip("animChallengeModeLocked"));
                    Sfx("clank");
                    return;
                }
                _menu.Play(Clip("animChallengeIntro"));
                _menu.IntroClip = Clip("animMenuChallengeIntro");
                _menu.ExtroClip = Clip("animMenuChallengeExtro");
                Sfx("frameFlip");
                _screen = MenuScreen.Challenge;
            });
        }

        // ---- Generate Puzzle: a new puzzle from one already solved, added to the end of the list

        private Transform _generateRow;

        private void ExtendMainMenu()
        {
            if (_gm != null && !_gm.GeneratedPuzzlesEnabled) return;   // the original menu
            try
            {
                var entry = _rig.Find(PEntry);
                var menu = _rig.Find(PMenu);
                if (CogsMenuPanelExtender.Extend(entry, menu))
                    _generateRow = CogsMenuPanelExtender.AddGenerateRow(entry, menu);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CogVR] Main menu not extended for Generate Puzzle: " + ex.Message);
            }
        }

        private void OnGenerate()
        {
            var template = PickGenerateTemplate();
            if (template == null || _lib == null)
            {
                // Nothing solved yet to build on: the panel shakes, like Challenge Mode when locked.
                At(100, () =>
                {
                    _menu.Play(Clip("animChallengeModeLocked"));
                    Sfx("clank");
                });
                return;
            }
            var rec = CogsGeneratedPuzzles.Create(template, UnityEngine.Random.Range(1, int.MaxValue));
            _lib.Levels.Add(CogsGeneratedPuzzles.MakeEntry(rec, template));
            _selection = _lib.Levels.Count - 1;
            Debug.Log($"[CogVR] Generated puzzle '{template.Title} #{rec.number}' (id {rec.id}) from level {template.Id}.");
            At(100, MainMenuExtro);
            At(800, () => EnterSelect(CogsGameMode.Basic));
        }

        /// <summary>
        /// A puzzle the player has solved at least once (End Credits aside), picked at random,
        /// favouring templates with fewer generated puzzles so far.
        /// </summary>
        private LevelEntry PickGenerateTemplate()
        {
            var levels = Levels;
            if (levels == null) return null;
            var pool = new List<(LevelEntry entry, float weight)>();
            float total = 0f;
            foreach (var e in levels)
            {
                if (e == null || e.IsGenerated || !CogsProgress.IsDone(e) || IsCreditsLevel(e)) continue;
                float w = 1f / (1 + CogsGeneratedPuzzles.CountFrom(e.Id));
                pool.Add((e, w));
                total += w;
            }
            if (pool.Count == 0) return null;
            float r = UnityEngine.Random.value * total;
            foreach (var (entry, weight) in pool)
            {
                r -= weight;
                if (r <= 0f) return entry;
            }
            return pool[pool.Count - 1].entry;
        }

        private static bool IsCreditsLevel(LevelEntry e)
        {
            return (e.PuzzlePath ?? string.Empty).IndexOf("credit", StringComparison.OrdinalIgnoreCase) >= 0
                || (e.Title ?? string.Empty).IndexOf("credit", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnChallengeBack()
        {
            At(100, () =>
            {
                _menu.Play(Clip("animChallengeExtro"));
                _menu.IntroClip = Clip("animMenuIntro");
                _menu.ExtroClip = Clip("animMenuExtro");
                Sfx("frameFlip");
                _screen = MenuScreen.Intro;
            });
        }

        private void OnChallengeMode(CogsGameMode mode)
        {
            At(100, MainMenuExtro);
            At(800, () => EnterSelect(mode));
        }

        private void OnHowto()
        {
            At(100, MainMenuExtro);
            At(300, () =>
            {
                _howtoMenu.ExtroClip = Clip("animHowtoMenuExtro");
                _howto.Intro();
                _howtoMenu.Intro(force: true);
                Sfx("frameIntro");
                _screen = MenuScreen.Howto;
            });
        }

        private void OnHowtoBack()
        {
            At(100, () =>
            {
                _howto.Extro();
                _howtoMenu.Extro();
                Sfx("frameExtro");
                MainMenuIntro();
                _screen = MenuScreen.Intro;
            });
        }

        private void OnHowtoNext()
        {
            At(100, () =>
            {
                _howtoMenu.Play(Clip("animHowtoFlip"));
                _howtoMenu.ExtroClip = Clip("animHowtoMenuFlipExtro");
                Sfx("frameFlip");
                _screen = MenuScreen.HowtoP2;
            });
        }

        private void OnHowtoUnflip()
        {
            At(100, () =>
            {
                _howtoMenu.Play(Clip("animHowtoUnflip"));
                _howtoMenu.ExtroClip = Clip("animHowtoMenuExtro");
                Sfx("frameFlip");
                _screen = MenuScreen.Howto;
            });
        }

        private void OnOptions()
        {
            At(100, MainMenuExtro);
            At(300, () =>
            {
                _options.Intro();
                _optionsMenu.Intro(force: true);
                Sfx("frameIntro");
                _screen = MenuScreen.Options;
            });
        }

        private void OnOptionsBack()
        {
            At(100, () =>
            {
                _options.Extro();
                _optionsMenu.Extro();
                Sfx("frameExtro");
                MainMenuIntro();
                _screen = MenuScreen.Intro;
            });
        }

        private void OnQuit()
        {
            At(100, MainMenuExtro);
            At(1500, () =>
            {
#if UNITY_EDITOR
                Debug.Log("[CogVR] Quit pressed (ignored in the Editor).");
                MainMenuIntro();
                _screen = MenuScreen.Intro;
#else
                Application.Quit();
#endif
            });
            Lock(1700f);
        }

        // ---------------------------------------------------------------- options

        // Left edge of a dial = 0, right edge = 1; the pointer swings ±41.5° like the original.
        private static float VolumeToAngle(float v) => (0.5f - v) * 1.45f * Mathf.Rad2Deg;

        private void OnVolumeDial(CogsUiKnob knob, Vector3 point, bool music, bool dragging = false)
        {
            if (knob == null) return;
            var col = knob.Collider.GetComponent<Collider>();
            if (col == null) return;
            Bounds b = col.bounds;
            float v = Mathf.Clamp01(Mathf.InverseLerp(b.min.x, b.max.x, point.x));
            float old = music ? _musicVolume : _fxVolume;
            if (dragging && Mathf.Abs(v - old) < 0.005f) return;
            knob.SetTarget(VolumeToAngle(v), dragging ? 60f : 250f);
            if (music) _musicVolume = v; else _fxVolume = v;
            ApplyVolumes();
            if (!dragging)
            {
                PlayerPrefs.SetFloat(music ? "CogVR_MusicVolume" : "CogVR_FxVolume", v);
                PlayerPrefs.Save();
                if (!music) Sfx("buttonPress");
            }
            else if (!music && Mathf.FloorToInt(v * 5f) != Mathf.FloorToInt(old * 5f))
            {
                Sfx("buttonPress", 0.5f);   // a tick as the effects needle crosses each band
            }
        }

        // ---- dragging the volume needles: while a dial is held, follow the pointer across it

        private bool _draggingMusic, _draggingFx;

        private void UpdateVolumeDrag()
        {
            DragDial(_musicKnob, true, ref _draggingMusic);
            DragDial(_fxKnob, false, ref _draggingFx);
        }

        private void DragDial(CogsUiKnob knob, bool music, ref bool dragging)
        {
            bool held = knob != null && knob.IsHeld && _screen == MenuScreen.Options;
            if (!held)
            {
                if (dragging)   // released: keep the setting
                {
                    dragging = false;
                    PlayerPrefs.SetFloat(music ? "CogVR_MusicVolume" : "CogVR_FxVolume", music ? _musicVolume : _fxVolume);
                    PlayerPrefs.Save();
                }
                return;
            }
            dragging = true;
            var col = knob.Collider.GetComponent<Collider>();
            if (col == null || !knob.Interactable.TryGetPointerRay(out Ray ray)) return;
            // Where the pointer crosses the dial's face (the menu faces the player along -Z).
            var face = new Plane(-_rig.transform.forward, col.bounds.center);
            if (face.Raycast(ray, out float dist))
                OnVolumeDial(knob, ray.GetPoint(dist), music, dragging: true);
        }

        private void ApplyVolumes()
        {
            // The two dials are independent: the listener stays at full volume, both music sources
            // follow the music dial every frame, and every effect is scaled by the effects dial
            // where it plays (PuzzleBoard.FxVolume). Before, the effects dial set the listener and
            // the music made up for it only up to 4x, so low effects pulled the music down too.
            AudioListener.volume = 1f;
            PuzzleBoard.MusicVolumeScale = _musicVolume;
            PuzzleBoard.FxVolume = _fxVolume;
        }

        // ---------------------------------------------------------------- puzzle select

        private void EnterSelect(CogsGameMode mode)
        {
            _mode = mode;
            foreach (var set in _basicSets) set.Text?.AnimReset();
            SetTexts("TextAwardChallengeBest", Str(mode == CogsGameMode.Moves ? "strBestMoves" : "strBestTime"));
            SelectIntro();
        }

        private void SelectIntro()
        {
            Sfx("frameIntro");
            _cntCogs?.Set(CogsProgress.TotalAwards(Levels));
            _cntCogs?.Rollback(5f);
            RefreshList();
            _scroller?.JumpTo(_selection, smooth: false);
            _select.Intro();
            ShowDetails(_selection);
            _screen = MenuScreen.Select;
        }

        /// <summary>
        /// Brings in the details and awards cards for a level. If another level's cards are
        /// showing, they slide out while the other copy slides in with the new level.
        /// </summary>
        private void ShowDetails(int index)
        {
            if (_activeSet >= 0 && _sets[_activeSet].Details.IsIn)
            {
                var cur = _sets[_activeSet];
                if (cur.Level == index)
                {
                    FillDetails(cur, index);    // same level: just refresh
                    return;
                }
                cur.Details.Extro();
                cur.Awards.Extro();
                _activeSet = 1 - _activeSet;
            }
            else if (_activeSet < 0)
            {
                _activeSet = 0;
            }

            var next = _sets[_activeSet];
            FillDetails(next, index);
            next.Text?.AnimReset();
            next.Details.Intro(force: true);
            next.Awards.Intro(force: true);
        }

        private IEnumerable<DetailsSet> AllSets
        {
            get
            {
                foreach (var set in _basicSets) yield return set;
                foreach (var set in _challengeSets) yield return set;
            }
        }

        private void HideDetails()
        {
            foreach (var set in AllSets)
            {
                set.Details.Extro();
                set.Awards.Extro();
            }
        }

        private void OnSelectBack()
        {
            At(100, () =>
            {
                _select.Extro();
                HideDetails();
                Sfx("frameExtro");
            });
            At(300, () =>
            {
                MainMenuIntro();
                _screen = _mode == CogsGameMode.Basic ? MenuScreen.Intro : MenuScreen.Challenge;
            });
        }

        private void OnSelectPlay()
        {
            At(100, () =>
            {
                if (IsLocked(_selection))
                {
                    _select.Play(Clip("animLocked"));
                    Sfx("clank");
                    return;
                }
                BeginLevel(_selection);
            });
        }

        // ---------------------------------------------------------------- playing

        // Set from BeginLevel until the new board has been built: until then the board still holds
        // the previous run's time and moves (a challenge retry would fail again at once).
        private bool _awaitingBoard;

        private void BeginLevel(int index)
        {
            _level = index;
            _levelEnding = false;
            _awaitingBoard = true;
            _pendingResult = null;
            CancelBoardFade();
            if (_creditsWaiting) { _creditsWaiting = false; SetTexts("textHudPause", Str("strPause")); }
            _select.Extro();
            HideDetails();
            HudIntro();
            Sfx("frameExtro");
            Sfx("frameHudIntro");
            if (_previewButton != null) _previewButton.Active = false;
            ResetHudCounters();
            OnLevelBuiltReset();
            HoldBoard(true);                   // until the iris has opened on it
            PuzzleBoard.PreferredMusic = _mode == CogsGameMode.Time ? "TimeMode" : "ambient1";
            // The challenges start from their own scrambles (SCRAMBLETIME / SCRAMBLEMOVES).
            PuzzleBoard.ScrambleChoice = _mode == CogsGameMode.Time ? PuzzleBoard.ScrambleKind.Time
                                       : _mode == CogsGameMode.Moves ? PuzzleBoard.ScrambleKind.Moves
                                       : PuzzleBoard.ScrambleKind.Normal;
            _clockTurn = 0f;
            _gm?.BeginLevel(index);
            _screen = MenuScreen.Hud;
            Lock(1000f);
        }

        /// <summary>Called by the game manager once the puzzle is built.</summary>
        public void OnLevelBuilt()
        {
            _awaitingBoard = false;
            // The puzzle starts behind the closed iris, then comes forward as the iris opens.
            StageBoardBehindIris();
            RevealBoard();

            bool hasTune = _board != null && _board.HasTargetTune;
            if (_previewButton != null) _previewButton.Active = hasTune;
            // The plaque beside the preview button shows music notes on tune puzzles, a plain
            // flourish otherwise (both sit in the same spot).
            if (_meshPreview != null) _meshPreview.gameObject.SetActive(hasTune);
            if (_meshNoPreview != null) _meshNoPreview.gameObject.SetActive(!hasTune);
            ShowTuneIndicators(hasTune && _board != null ? _board.TuneChimeCount : 0);
        }

        // ---- the puzzle and the iris: hidden behind it while starting or paused
        //
        // A new puzzle starts just behind the iris and stays there when the iris opens: the
        // player brings it forward with the thumbstick if they want it closer (it would cover
        // the timers otherwise). Pause slides it back behind the iris from wherever the player
        // put it, hides it, and locks it; unpause returns it to exactly that spot.

        private const float BoardSlideMs = 700f;
        // Metres. The desktop view places puzzles from a fixed anchor, which can leave them more
        // than a metre in front of the iris; the thumbstick reaches 2.2 m back, so this stays inside it.
        private const float MaxPushBehindIris = 2.0f;
        private Transform _boardTf;
        private PuzzleBoxManipulator _manip;
        private Vector3 _slideFrom, _slideTo;
        private float _slideT = 1f;
        private bool _hideAfterSlide, _releaseAfterSlide;
        private Vector3 _playPosition;               // where the player had it when paused
        private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();

        private Transform BoardTransform
        {
            get
            {
                if (_boardTf == null && _board != null)
                {
                    _manip = _board.GetComponentInParent<PuzzleBoxManipulator>();
                    _boardTf = _manip != null ? _manip.transform : _board.transform;
                }
                return _boardTf;
            }
        }

        /// <summary>How far the board must move back (+Z) for all of it to sit behind the iris.</summary>
        private float PushBehindIris()
        {
            var tf = BoardTransform;
            if (tf == null) return 0f;
            var irisTf = _rig.Find(PIris);
            float irisZ = irisTf != null ? irisTf.position.z : _rig.transform.position.z;
            // Only the machine's meshes: particle emitters (steam, rocket flames) report huge
            // bounds that pushed the puzzle metres away.
            bool any = false;
            Bounds b = default;
            foreach (var r in tf.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            if (!any) return 0f;
            float push = irisZ + 0.12f - b.min.z;
            if (push > MaxPushBehindIris)
                Debug.LogWarning($"[CogVR] Puzzle is {push:F2} m in front of the iris; moving it back only {MaxPushBehindIris:F1} m.");
            return Mathf.Clamp(push, 0f, MaxPushBehindIris);
        }

        /// <summary>A freshly built puzzle: place it just behind the iris, where it starts.</summary>
        private void StageBoardBehindIris()
        {
            ShowBoardRenderers();
            _slideT = 1f;
            var tf = BoardTransform;
            if (tf != null) tf.position += Vector3.forward * PushBehindIris();
            _iris.Pause();
            HoldBoard(true);
        }

        /// <summary>Opens the iris on a newly started puzzle, leaving the puzzle where it is.</summary>
        private void RevealBoard()
        {
            ShowBoardRenderers();
            _iris.Unpause();
            Sfx("irisOpen");
            At(BoardSlideMs, () =>
            {
                if (_levelEnding || _screen != MenuScreen.Hud) return;
                HoldBoard(false);
                // Testing: play through the levels with the solver.
                if (_gm != null && _gm.AutoPlayLevels && _board != null && !_board.IsSolved && !_board.IsAutoSolving)
                    _board.SolvePuzzleForTesting();
            });
        }

        /// <summary>Pause or level end: slide it behind the iris from where the player had it, then hide it.</summary>
        private void SendBoardBack()
        {
            var tf = BoardTransform;
            HoldBoard(true);
            _iris.Pause();
            Sfx("irisClose");
            if (tf == null) return;
            _playPosition = tf.position;
            StartSlide(tf.position, tf.position + Vector3.forward * PushBehindIris(), hideAfter: true, releaseAfter: false);
        }

        /// <summary>Unpause: show it again and return it to exactly where the player had it.</summary>
        private void ReturnBoard()
        {
            var tf = BoardTransform;
            ShowBoardRenderers();
            _iris.Unpause();
            Sfx("irisOpen");
            if (tf == null) { HoldBoard(false); return; }
            StartSlide(tf.position, _playPosition, hideAfter: false, releaseAfter: true);
        }

        // ---- the end of a level: fade the machine out behind the closing iris

        private const float BoardFadeMs = 1000f;
        private CogsUiFadeGroup _boardFade;
        private float _boardFadeT = -1f;     // 0..1 while fading, -1 when no fade is running
        private Action _whenBoardGone;

        private void FadeBoardAway()
        {
            var tf = BoardTransform;
            HoldBoard(true);
            _iris.Pause();
            Sfx("irisClose");
            _boardFade?.Dispose();
            _boardFade = null;
            _boardFadeT = -1f;
            if (tf == null) return;
            _boardFade = new CogsUiFadeGroup();
            foreach (var r in tf.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || !r.enabled) continue;
                _boardFade.Add(r);
            }
            // Steam and sparks: stop making more and let what is out die away.
            foreach (var ps in tf.GetComponentsInChildren<ParticleSystem>())
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            _boardFadeT = 0f;
        }

        private void CancelBoardFade()
        {
            _whenBoardGone = null;
            _boardFade?.Dispose();
            _boardFade = null;
            _boardFadeT = -1f;
        }

        private void TickBoardFade(float dtMs)
        {
            if (_boardFadeT >= 0f && _boardFadeT < 1f)
            {
                _boardFadeT = Mathf.Min(1f, _boardFadeT + dtMs / BoardFadeMs);
                _boardFade?.SetAlpha(1f - Mathf.SmoothStep(0f, 1f, _boardFadeT));
            }
            // Remove it once the iris is fully shut and the fade is over.
            if (_whenBoardGone != null && _iris != null && _iris.PauseComplete && (_boardFadeT < 0f || _boardFadeT >= 1f))
            {
                var next = _whenBoardGone;
                _whenBoardGone = null;
                next();
                _boardFade?.Dispose();   // the board is gone; drop the faded copies
                _boardFade = null;
                _boardFadeT = -1f;
            }
        }

        private void StartSlide(Vector3 from, Vector3 to, bool hideAfter, bool releaseAfter)
        {
            _slideFrom = from;
            _slideTo = to;
            _slideT = 0f;
            _hideAfterSlide = hideAfter;
            _releaseAfterSlide = releaseAfter;
        }

        private void TickBoardSlide(float dtMs)
        {
            if (_slideT >= 1f) return;
            var tf = BoardTransform;
            _slideT = Mathf.Min(1f, _slideT + dtMs / BoardSlideMs);
            if (tf != null) tf.position = Vector3.Lerp(_slideFrom, _slideTo, Mathf.SmoothStep(0f, 1f, _slideT));
            if (_slideT < 1f) return;
            if (_hideAfterSlide) HideBoardRenderers();   // big machines (propellers, rockets) would show round the iris
            if (_releaseAfterSlide && !_levelEnding) HoldBoard(false);
        }

        /// <summary>While held: no clock, no tile moves, and the player can't grab, turn or move the puzzle.</summary>
        private void HoldBoard(bool held)
        {
            PuzzleBoard.ClockHeld = held;
            var _ = BoardTransform;
            if (_manip != null) _manip.enabled = !held;
        }

        private void HideBoardRenderers()
        {
            var tf = BoardTransform;
            if (tf == null) return;
            foreach (var r in tf.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                r.enabled = false;
                _hiddenRenderers.Add(r);
            }
        }

        /// <summary>
        /// A generated puzzle is being made: the board was built (from the original) in front of the
        /// iris, so keep it out of sight until OnLevelBuilt stages the finished one behind the iris.
        /// </summary>
        public void HideBoardWhilePreparing()
        {
            _awaitingBoard = true;
            HideBoardRenderers();
        }

        private void ShowBoardRenderers()
        {
            foreach (var r in _hiddenRenderers) if (r != null) r.enabled = true;
            _hiddenRenderers.Clear();
        }

        // ---- tune indicator tabs on the HUD lid: one per chime in the tune, popping up as it rings

        private const float TabRise = 0.27f;
        private readonly Transform[] _tuneBases = new Transform[6];
        private readonly Transform[] _tuneTabs = new Transform[6];
        private readonly float[] _tuneStrikeMs = { 9999f, 9999f, 9999f, 9999f, 9999f, 9999f };
        private readonly float[] _tuneStartY = new float[6];
        private int _tuneCount;
        private Transform _meshPreview, _meshNoPreview;

        private void BuildTuneIndicators()
        {
            _meshPreview = _rig.Find(PHudQuit + "/uiMeshPreview");
            _meshNoPreview = _rig.Find(PHudQuit + "/uiMeshNoPreview");
            for (int i = 0; i < 6; i++)
            {
                _tuneBases[i] = _rig.Find($"{PHudQuit}/uiTuneIndicatorBase {i}");
                _tuneTabs[i] = _tuneBases[i] != null ? _tuneBases[i].Find("uiTuneIndicatorTab") : null;
            }
            if (_board != null) _board.OnChimeStruck += StrikeTuneIndicator;
            OnLevelBuiltReset();
        }

        private void OnLevelBuiltReset()
        {
            if (_meshPreview != null) _meshPreview.gameObject.SetActive(false);
            if (_meshNoPreview != null) _meshNoPreview.gameObject.SetActive(true);
            ShowTuneIndicators(0);
        }

        private void ShowTuneIndicators(int count)
        {
            _tuneCount = count;
            float half = (count - 1) * 0.36f * 0.5f;
            for (int i = 0; i < 6; i++)
            {
                if (_tuneBases[i] == null) continue;
                bool on = i < count;
                _tuneBases[i].gameObject.SetActive(on);
                if (on) _tuneBases[i].localPosition = new Vector3(-1.3f - half + i * 0.36f, 0.8f, -0.6f);
                _tuneStrikeMs[i] = 9999f;
                if (_tuneTabs[i] != null) _tuneTabs[i].localPosition = Vector3.zero;
            }
        }

        private void StrikeTuneIndicator(int soundId)
        {
            if (soundId < 0 || soundId >= _tuneCount || _tuneTabs[soundId] == null) return;
            _tuneStartY[soundId] = _tuneTabs[soundId].localPosition.y;
            _tuneStrikeMs[soundId] = 0f;
        }

        private void TickTuneIndicators(float dtMs)
        {
            for (int i = 0; i < _tuneCount; i++)
            {
                var tab = _tuneTabs[i];
                if (tab == null || _tuneStrikeMs[i] > 800f) continue;
                float t = _tuneStrikeMs[i] += dtMs;
                float y;
                if (t < 75f) y = _tuneStartY[i] + (TabRise - _tuneStartY[i]) * t / 75f;   // pop up
                else if (t < 200f) y = TabRise;                                               // hold
                else if (t < 800f) y = TabRise * (1f - (t - 200f) / 600f);                    // sink back
                else y = 0f;
                tab.localPosition = new Vector3(0f, y, 0f);
            }
        }

        // ---- music: the menu theme whenever no puzzle is on the table

        private AudioSource _music;
        private const float MusicBaseVolume = 0.22f;

        private void UpdateMenuMusic()
        {
            if (_music == null) return;
            bool wantMenu = _board == null || !_board.gameObject.activeInHierarchy;
            _music.volume = Mathf.Clamp01(MusicBaseVolume * PuzzleBoard.MusicVolumeScale);
            if (wantMenu && !_music.isPlaying)
            {
                if (_music.clip == null) _music.clip = _lib.ResolveAudio("ambient0");
                if (_music.clip != null) _music.Play();
            }
            else if (!wantMenu && _music.isPlaying)
            {
                _music.Stop();
            }
        }

        // ---- headset system menu: keep rendering, stop the clock

        private void OnApplicationFocus(bool focused)
        {
            PuzzleBoard.ClockPaused = !focused;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) PuzzleBoard.ClockPaused = true;
        }

        private void HudIntro()
        {
            foreach (var w in new CogsUiWidget[] { _hudTimer, _hudCounter, _hudDrivewheel, _hudPause, _hudPauseButton, _hudQuit, _hudCounterweight })
                w?.AnimReset();
            _hud.Intro(force: true);
            _hudUpper.Intro(force: true);
            _hudLower.Intro(force: true);
            bool basic = _mode == CogsGameMode.Basic;
            if (basic)
            {
                _hudTimer.Intro(force: true);
                _hudCounter.Intro(force: true);
            }
            else
            {
                _hudTimer.HideNow();
                _hudCounter.HideNow();
            }
            if (_hudClock != null) _hudClock.gameObject.SetActive(!basic);
            AttachSolveRow(basic);
            _hudDrivewheel.Intro(force: true);
        }

        private void HudExtro()
        {
            _hud.Extro();
            _hudUpper.Extro();
            _hudLower.Extro();
        }

        private void PlayPauseAnims(bool pausing)
        {
            string s = pausing ? "OnPause" : "OnUnpause";
            _hudPause.Play(Clip($"animUIFrameHudPause{s}"));
            _hudPauseButton.Play(Clip($"animUIPauseButton{s}"));
            _hudQuit.Play(Clip($"animUIFrameHudQuit{s}"));
            _hudCounterweight.Play(Clip($"animHudCounterweight{s}"));
        }

        private bool _creditsWaiting;

        private void OnPause()
        {
            if (_creditsWaiting)
            {
                // Done reading the credits: close up and show the results.
                _creditsWaiting = false;
                _screen = MenuScreen.None;
                SetTexts("textHudPause", Str("strPause"));
                var show = _pendingResult;
                _pendingResult = null;
                show?.Invoke();
                return;
            }
            // A generated puzzle is still being made behind the iris: nothing to pause yet.
            if (_awaitingBoard || (_board != null && _board.IsGeneratingScramble)) return;
            if (_board != null && _board.IsAutoSolving) _board.StopAutoSolver();
            At(100, () =>
            {
                // Pressed just as a challenge ran out (time or moves): the fail panel takes over.
                if (_levelEnding) return;
                PlayPauseAnims(true);
                SendBoardBack();
                ShowDetails(_level);
                _screen = MenuScreen.Pause;
            });
        }

        private void OnUnpause()
        {
            At(100, () =>
            {
                PlayPauseAnims(false);
                ReturnBoard();
                HideDetails();
                _screen = MenuScreen.Hud;
            });
        }

        private void OnRetry()
        {
            At(100, () =>
            {
                if (_screen == MenuScreen.Pause)
                {
                    PlayPauseAnims(false);
                    HideDetails();
                }
                _iris.Pause();                    // the reloaded puzzle comes in from behind the iris
                HoldBoard(true);
                _levelEnding = false;
                _pendingResult = null;
                CancelBoardFade();
                if (_previewButton != null) _previewButton.Active = false;
                ResetHudCounters();
                _gm?.RetryLevel();
                _screen = MenuScreen.Hud;
            });
            Lock(1000f);
        }

        private void OnEndLevel()
        {
            At(100, () =>
            {
                if (_screen == MenuScreen.Pause) HideDetails();
                _iris.Pause();
                HudExtro();
                Sfx("frameExtro");
                _gm?.AbortLevel();
                _screen = MenuScreen.None;
            });
            At(800, SelectIntro);
        }

        /// <summary>
        /// Called by the game manager when the puzzle is solved, before it saves anything,
        /// so the debrief can compare against the previous bests.
        /// </summary>
        public void NotifySolved(int levelIndex, int moves, float elapsedSeconds, bool solverUsed)
        {
            if (!IsRunning || _levelEnding) return;
            _levelEnding = true;
            _level = levelIndex;
            var e = LevelAt(levelIndex);

            // Gather the previous state now; prefs are updated after this call returns.
            bool prevDone = CogsProgress.IsDone(e);
            int prevTime = CogsProgress.TimeScore(e, CogsProgress.BestTime(e));
            int prevMoves = CogsProgress.MovesScore(e, CogsProgress.BestMoves(e));

            if (!solverUsed && _mode != CogsGameMode.Basic)
                CogsProgress.RecordChallenge(e, _mode, _mode == CogsGameMode.Time ? Mathf.RoundToInt(elapsedSeconds) : moves);

            // The result is already recorded (the game manager saves it right after this call).
            // Let the machine's finishing show play out (jack-in-the-box, balloons, rocket...),
            // then close the iris over it and bring in the results.
            _screen = MenuScreen.None;
            _pendingResult = () =>
            {
                // The iris closes while the finished machine fades away where it is (a rocket or
                // balloons may be well up and outside the iris); it is only removed once both are done.
                FadeBoardAway();
                _whenBoardGone = () =>
                {
                    _gm?.AbortLevel();
                    if (_mode == CogsGameMode.Basic)
                        ShowDebrief(e, moves, elapsedSeconds, prevDone, prevTime, prevMoves, solverUsed);
                    else
                        ShowChallengeSuccess(solverUsed);
                };
            };
        }

        private void ShowDebrief(LevelEntry e, int moves, float elapsed, bool prevDone, int prevTime, int prevMoves, bool solverUsed)
        {
            HideDetails();
            HudExtro();
            _cntDebriefTime?.Set(Mathf.RoundToInt(elapsed));
            _cntDebriefMoves?.Set(moves);

            int newTime = solverUsed ? 0 : CogsProgress.TimeScore(e, elapsed);
            int newMoves = solverUsed ? 0 : CogsProgress.MovesScore(e, moves);
            int done = prevDone ? 1 : 0;
            int innerTime = Mathf.Min(prevTime, newTime);
            int innerMoves = Mathf.Min(prevMoves, newMoves);
            if (solverUsed) { innerTime = prevTime; innerMoves = prevMoves; }

            SetRotator(_rotDone, done);
            SetRotator(_rotTime, innerTime);
            SetRotator(_rotMoves, innerMoves);

            float delay = 1200f;
            if (!solverUsed && done == 0)
            {
                var clip = Clip("animDebriefRotDone90");
                _rotDoneOuter.Play(clip, delay);
                SfxAt(delay, "awardRotate90");
                SfxAt(delay + (clip != null ? clip.DurationMs : 0f), "awardChimeGold");
                delay += 750f;
            }
            else _rotDoneOuter.Play(Clip("animDebriefRot0"));

            delay = RotateAward(_rotTimeOuter, "Time", newTime - innerTime, newTime, delay);
            RotateAward(_rotMovesOuter, "Moves", newMoves - innerMoves, newMoves, delay);

            bool tripleGold = newTime == 3 && newMoves == 3;
            if (tripleGold && !solverUsed) CogsProgress.RecordMasterMechanic(e);
            if (_debriefTripleGold != null) _debriefTripleGold.gameObject.SetActive(tripleGold);
            if (_debriefMesh != null) _debriefMesh.gameObject.SetActive(!tripleGold);
            if (_debriefButtonBase != null)
                _debriefButtonBase.localPosition = new Vector3(-0.96f, tripleGold ? -2.6f : -1.5f, -1.75f);
            if (_texts.TryGetValue("textDebriefContinue", out var cont))
                foreach (var t in cont) if (t != null) t.transform.localPosition = new Vector3(0.26f, tripleGold ? -2.6f : -1.5f, -1.61f);
            SetTextsActive("textDebriefMasterMechanic", tripleGold);
            SetTexts("textDebriefSolution", solverUsed ? "Solver" : Str("strSolutionFound"));

            _debrief.Intro();
            Sfx("frameSuccessIntro");
            Sfx("frameExtro");
            _screen = MenuScreen.Debrief;
            AutoContinue(_debrief, MenuScreen.Debrief);
        }

        private static void SetRotator(Transform rot, int quarterTurns)
        {
            if (rot != null) rot.localRotation = Quaternion.AngleAxis(90f * quarterTurns, Vector3.up);
        }

        private float RotateAward(CogsUiWidget outer, string kind, int steps, int newScore, float delay)
        {
            if (steps <= 0)
            {
                outer.Play(Clip("animDebriefRot0"));
                return delay;
            }
            steps = Mathf.Clamp(steps, 1, 3);
            var clip = Clip($"animDebriefRot{kind}{steps * 90}");
            outer.Play(clip, delay);
            SfxAt(delay, $"awardRotate{steps * 90}");
            string chime = newScore >= 3 ? "awardChimeGold" : newScore == 2 ? "awardChimeSilver" : "awardChimeBronze";
            SfxAt(delay + (clip != null ? clip.DurationMs : 0f), chime);
            return delay + 750f;
        }

        /// <summary>Testing (auto-play): leave the results screen for the next level once it has been shown.</summary>
        private void AutoContinue(CogsUiFrame panel, MenuScreen screen)
        {
            if (_gm == null || !_gm.AutoPlayLevels) return;
            At(AutoContinueMs, () => { if (_screen == screen) OnExitResult(panel, nextLevel: true); });
        }

        private const int AutoContinueMs = 4500;   // long enough to read the results
        private const int AutoStartMs = 2500;      // the list and cards settle first

        private void ShowChallengeSuccess(bool solverUsed)
        {
            // The gold award cog and stars only for a challenge won by the player (a solver run
            // isn't recorded, so it doesn't show them either).
            var panel = _rig.Find(PSuccess);
            if (panel != null)
            {
                bool generated = LevelAt(_selection) != null && LevelAt(_selection).IsGenerated;
                foreach (string part in new[] { "award", "star 0", "star 1", "star 2" })
                {
                    var tf = panel.Find(part);
                    if (tf != null) tf.gameObject.SetActive(!solverUsed && (part == "award" || !generated));
                }
            }
            HideDetails();
            HudExtro();
            _success.Intro();
            Sfx("frameSuccessIntro");
            Sfx("frameExtro");
            _screen = MenuScreen.ChallengeSuccess;
            AutoContinue(_success, MenuScreen.ChallengeSuccess);
        }

        private void ChallengeFailed()
        {
            if (_levelEnding) return;
            _levelEnding = true;
            SendBoardBack();
            _screen = MenuScreen.None;
            At(1100, () =>
            {
                _gm?.AbortLevel();
                HideDetails();
                HudExtro();
                SetTexts("textChallengeFailHeader", Str(_mode == CogsGameMode.Time ? "strOutOfTime" : "strOutOfMoves"));
                _fail.Intro();
                Sfx("frameFailureIntro");
                Sfx("frameExtro");
                _screen = MenuScreen.ChallengeFail;
            });
        }

        private void OnExitResult(CogsUiFrame frame, bool nextLevel)
        {
            At(100, () =>
            {
                frame.Extro();
                Sfx("frameExtro");
            });
            At(300, () =>
            {
                bool advanced = false;
                if (nextLevel && Levels != null && _level + 1 < Levels.Count)
                {
                    _selection = _level + 1;
                    advanced = true;
                }
                else if (_level >= 0)
                    _selection = _level;
                SelectIntro();
                // Testing (auto-play): start the next puzzle too; stops after the last one.
                if (advanced && _gm != null && _gm.AutoPlayLevels)
                    At(AutoStartMs, () => { if (_screen == MenuScreen.Select) OnSelectPlay(); });
            });
        }

        private void OnFailRetry()
        {
            At(100, () =>
            {
                _fail.Extro();
                Sfx("frameExtro");
            });
            At(300, () => BeginLevel(_level));
        }

        // ================================================================ per frame

        private void Update()
        {
            if (!IsRunning) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime * 1000f, 100f);
            _clock += dt;

            for (int i = 0; i < _widgets.Count; i++) _widgets[i].Tick(dt);
            for (int i = 0; i < _knobs.Count; i++) _knobs[i]?.Tick(dt);
            for (int i = 0; i < _counters.Count; i++) _counters[i].Tick(dt);
            _iris?.Tick(dt);
            if (_scroller != null)
            {
                bool selecting = _screen == MenuScreen.Select;
                int hold = selecting && _knobUp != null && _knobUp.IsHeld ? -1 : selecting && _knobDown != null && _knobDown.IsHeld ? 1 : 0;
                // Either thumbstick up/down scrolls the list, like holding the arrow gears.
                if (hold == 0 && selecting) hold = StickScrollDirection();
                _scroller.SetHold(hold);
                _scroller.Tick(dt);
            }

            RunTimeline();
            TickTuneIndicators(dt);
            TickBoardSlide(dt);
            TickBoardFade(dt);
            UpdateVolumeDrag();
            UpdateMenuMusic();
            // Last, after the timeline has switched panels on and set their first pose, so a panel
            // never draws a frame at full strength before its fade applies.
            for (int i = 0; i < _faders.Count; i++) _faders[i].Tick();
            TickSolveRowFade();

            if (_pendingResult != null && !_creditsWaiting && _board != null && _board.gameObject.activeInHierarchy &&
                _board.IsSolved && _board.HasCreditsScroll && !(_gm != null && _gm.AutoPlayLevels))
            {
                // The credits: let the player read them; the Pause button (now "Continue") ends it.
                _creditsWaiting = true;
                _screen = MenuScreen.Hud;
                SetTexts("textHudPause", Str("strContinue"));
            }
            if (_pendingResult != null && !_creditsWaiting && (_board == null || !_board.gameObject.activeInHierarchy || _board.IsSolveShowFinished))
            {
                var show = _pendingResult;
                _pendingResult = null;
                show();
            }

            if ((_screen == MenuScreen.Hud || _screen == MenuScreen.Pause) && _board != null && !_levelEnding && !_awaitingBoard)
            {
                UpdateHud();
                UpdateSolveLabel();
            }
        }

        private void UpdateHud()
        {
            var e = LevelAt(_level);
            float t = _board.ElapsedTime;
            int moves = _board.MoveCount;

            if (_mode == CogsGameMode.Basic)
            {
                _cntTime?.SetPosition(t);
                if (_cntMoves != null && _cntMoves.Value != moves) _cntMoves.Value = moves;
                if (e != null && _screen == MenuScreen.Hud) UpdateAwardTargets(e, t, moves);
                return;
            }

            if (_screen != MenuScreen.Hud) return;
            bool hasTune = _previewButton != null && _previewButton.Active;
            if (_mode == CogsGameMode.Time)
            {
                SetClockHand(t / TimeChallengeLimitSec, smooth: false);
                if (t >= TimeChallengeLimitSec && !_board.IsSolved && !_board.WasSolverUsed) ChallengeFailed();
            }
            else
            {
                int limit = hasTune ? MovesChallengeLimit + 1 : MovesChallengeLimit;
                SetClockHand((float)moves / MovesChallengeLimit, smooth: true);
                // The last allowed move may be the solving one: the gears and chimes need a moment
                // to show it, so only fail once the machine has had time to settle (or at once if
                // another move is made). Solver runs aren't recorded, so they never fail.
                if (_board.IsSolved || _board.WasSolverUsed) _outOfMovesAt = -1f;
                else if (moves > limit) ChallengeFailed();
                else if (moves == limit)
                {
                    if (_outOfMovesAt < 0f) _outOfMovesAt = _clock;
                    if (_clock - _outOfMovesAt >= (hasTune ? OutOfMovesSettleTuneMs : OutOfMovesSettleMs)) ChallengeFailed();
                }
                else _outOfMovesAt = -1f;
            }
        }

        /// <summary>
        /// The challenge clock: the hand starts at twelve and goes once round, clockwise, as the
        /// time or the moves run out (moves step the hand round with a short sweep).
        /// </summary>
        private void SetClockHand(float used, bool smooth)
        {
            if (_clockHand == null) return;
            used = Mathf.Clamp01(used);
            _clockTurn = smooth ? Mathf.MoveTowards(_clockTurn, used, Time.unscaledDeltaTime * 0.6f) : used;
            _clockHand.localRotation = Quaternion.AngleAxis(-360f * _clockTurn, Vector3.forward);
        }

        private static int TimeTarget(LevelEntry e, int level) => level == 0 ? e.TimeGold : level == 1 ? e.TimeSilver : e.TimeBronze;
        private static int MovesTarget(LevelEntry e, int level) => level == 0 ? e.MoveGold : level == 1 ? e.MoveSilver : e.MoveBronze;

        /// <summary>Resets the HUD counters and award dials for a fresh run of a level.</summary>
        private void ResetHudCounters()
        {
            var e = LevelAt(_level);
            _clockTurn = 0f;
            _outOfMovesAt = -1f;
            if (_clockHand != null) _clockHand.localRotation = Quaternion.identity;
            _awardTimeLevel = 0;
            _awardMovesLevel = 0;
            _cntTime?.Set(0);
            _cntMoves?.Set(0);
            _dialAwardTime?.SetNow(0f);
            _dialAwardMoves?.SetNow(0f);
            if (e != null)
            {
                _cntAwardTime?.Set(e.TimeGold);
                _cntAwardMoves?.Set(e.MoveGold);
                _nextTimeNotify = e.TimeGold - 5.5f;
            }
        }

        /// <summary>
        /// As the clock and move count pass each award target, the target counter spins to the
        /// next one and its cog dial turns a quarter (gold, silver, bronze, none).
        /// </summary>
        private void UpdateAwardTargets(LevelEntry e, float t, int moves)
        {
            if (_cntAwardMoves != null && moves > _cntAwardMoves.Value && _awardMovesLevel < 3)
            {
                _awardMovesLevel++;
                if (_awardMovesLevel <= 2) _cntAwardMoves.Value = MovesTarget(e, _awardMovesLevel);
                _dialAwardMoves?.SetTarget(90f * _awardMovesLevel, 500f);
                Sfx("moveAwardNotify");
            }
            if (t >= _nextTimeNotify && _awardTimeLevel < 3)
            {
                Sfx("timeAwardNotify");
                _nextTimeNotify = _awardTimeLevel + 1 <= 2 ? TimeTarget(e, _awardTimeLevel + 1) - 5.5f : _nextTimeNotify + 100f;
            }
            if (_cntAwardTime != null && t - 0.5f > _cntAwardTime.Value && _awardTimeLevel < 3)
            {
                _awardTimeLevel++;
                if (_awardTimeLevel <= 2) _cntAwardTime.Value = TimeTarget(e, _awardTimeLevel);
                _dialAwardTime?.SetTarget(90f * _awardTimeLevel, 500f);
            }
        }

        // ---------------------------------------------------------------- helpers

        private bool CanClick(params MenuScreen[] screens)
        {
            if (_clock < _lockedUntil) return false;
            if (screens != null && screens.Length > 0 && Array.IndexOf(screens, _screen) < 0) return false;
            for (int i = 0; i < _widgets.Count; i++)
                if (_widgets[i].IsBlocking) return false;
            return true;
        }

        private void Lock(float ms) => _lockedUntil = Mathf.Max(_lockedUntil, _clock + ms);

        /// <summary>Runs an action this many ms after the click that scheduled it.</summary>
        private void At(float ms, Action action)
        {
            _timeline.Add((_clock + ms, action));
        }

        private void RunTimeline()
        {
            for (int guard = 0; guard < 32 && _timeline.Count > 0; guard++)
            {
                int due = -1;
                for (int i = 0; i < _timeline.Count; i++)
                    if (_timeline[i].at <= _clock && (due < 0 || _timeline[i].at < _timeline[due].at)) due = i;
                if (due < 0) break;
                var a = _timeline[due].action;
                _timeline.RemoveAt(due);
                try { a?.Invoke(); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        private void Sfx(string clipName, float volume = 0.8f)
        {
            var clip = _lib != null ? _lib.ResolveAudio(clipName) : null;
            if (clip != null && _audio != null) _audio.PlayOneShot(clip, volume * _fxVolume);
        }

        private void SfxAt(float ms, string clipName) => At(ms, () => Sfx(clipName));
    }
}
