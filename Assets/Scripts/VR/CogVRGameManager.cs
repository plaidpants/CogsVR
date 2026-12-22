using System.Collections.Generic;
using CogVR.CogsData;
using CogVR.Simulation;
using TMPro;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// Coordinates level loading, board lifecycle, and world-space VR HUD updates.
    /// </summary>
    public class CogVRGameManager : MonoBehaviour
    {
        [Header("Scene References")]
        [Header("Testing")]
        [Tooltip("Solver runs count as if the puzzle were solved by hand: time, moves, awards and challenge wins are recorded.")]
        [SerializeField] private bool solverRunsCount;
        [Tooltip("Plays through the levels: the solver starts on each puzzle once it is revealed, and the results are continued past automatically.")]
        [SerializeField] private bool autoPlayLevels;
        [Tooltip("Show the Solve button (built-in solver) on the timer tower.")]
        [SerializeField] private bool showSolveButton = true;
        [Tooltip("Generated puzzles: the Generate Puzzle button on the main menu (its panel one row taller) and the puzzles it made in the list. Off: the original menu and list; generated puzzles are kept for when it's back on. Read at start.")]
        [SerializeField] private bool enableGeneratedPuzzles = true;
        [Tooltip("Which controller model to show. Auto matches the headset; pick one to try controllers you don't have (can be changed while playing).")]
        [SerializeField] private CogVRControllerModel controllerModel = CogVRControllerModel.Auto;
        public bool ShowSolveButton => showSolveButton;
        public bool GeneratedPuzzlesEnabled => enableGeneratedPuzzles;
        public bool SolverRunsCount => solverRunsCount;
        public bool AutoPlayLevels => autoPlayLevels;

        [SerializeField] private CogsAssetLibrary assetLibrary;
        [SerializeField] private PuzzleBoard puzzleBoard;
        [SerializeField] private PuzzleBoxManipulator boxManipulator;

        [Header("World-Space HUD (Optional)")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text movesText;
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private SteampunkClockHud clockHud;

        private int _currentLevelIndex;
        private int _loadGeneration;
        private int _lastShownMoves = -1;
        private int _lastShownSec = -1;
        private AudioSource _uiAudioSource;
        private TMP_Text _solveBtnLabel;
        private UnityEngine.UI.Image _solveBtnImage;
        private GameObject _playTuneBtnGo;
        private TMP_Text _playTuneBtnLabel;
        private TMP_Text _resetBtnLabel;
        private bool _waitingForCogsData;
        private CogsMechanicalUiRig _mechanicalUiRig;
        private CogsMenuController _menu;

        private bool MenuActive => _menu != null && _menu.IsRunning;
        public int CurrentLevelIndex => _currentLevelIndex;

        private static readonly Color DefaultButtonColor = new Color(0.55f, 0.38f, 0.18f, 1f);
        private static readonly Color StopButtonColor = new Color(0.72f, 0.24f, 0.18f, 1f);
        private static readonly Color TuneButtonColor = new Color(0.26f, 0.45f, 0.52f, 1f);

        private void Awake()
        {
            CogVRControllerSkin.Override = controllerModel;
            Application.runInBackground = true;
            _uiAudioSource = gameObject.AddComponent<AudioSource>();
            _uiAudioSource.spatialBlend = 0f;
        }

        private void OnValidate()
        {
            if (Application.isPlaying) CogVRControllerSkin.Override = controllerModel;
        }

        private void Start()
        {
            if (assetLibrary == null) assetLibrary = FindObjectOfType<CogsAssetLibrary>();
            if (puzzleBoard == null) puzzleBoard = FindObjectOfType<PuzzleBoard>();
            if (boxManipulator == null && puzzleBoard != null)
                boxManipulator = puzzleBoard.GetComponent<PuzzleBoxManipulator>();

            if (puzzleBoard != null)
            {
                puzzleBoard.OnMoveCountChanged += HandleMovesChanged;
                puzzleBoard.OnPuzzleSolved += HandlePuzzleSolved;
                puzzleBoard.OnAutoSolveStateChanged += HandleAutoSolveStateChanged;
                puzzleBoard.OnTuneSampleStateChanged += HandleTuneSampleStateChanged;
            }

            EnsureHudButtons();

            if (assetLibrary != null)
                StartCoroutine(BootstrapAssetsAndStart());
        }

        private System.Collections.IEnumerator BootstrapAssetsAndStart()
        {
            _waitingForCogsData = false;
            if (titleText != null) titleText.text = "Cogs VR";
            if (statusText != null) statusText.text = "Checking Cogs game files...";
            // The old status canvas is hidden on the dark stage; this is what the player sees.
            if (_loading != null) _loading.Finish();   // a retry starts with a fresh panel
            _loading = CogVRLoadingPanel.Create();

            bool ready = false;
            string errMsg = null;
            yield return assetLibrary.EnsureAssetsReady(
                status =>
                {
                    if (statusText != null) statusText.text = status;
                    if (_loading != null) _loading.Report(status);
                },
                (ok, msg) => { ready = ok; errMsg = msg; });

            if (!ready)
            {
                _waitingForCogsData = true;
                if (titleText != null) titleText.text = "Cogs VR Setup";
                if (statusText != null) statusText.text = errMsg;
                ShowSetupFailure(errMsg);
                if (_resetBtnLabel != null) _resetBtnLabel.text = "Retry";
                yield break;
            }

            if (_resetBtnLabel != null) _resetBtnLabel.text = "Reset";
            CogsGeneratedPuzzles.Enabled = enableGeneratedPuzzles;
            yield return assetLibrary.LoadLevelCatalog(() =>
            {
                if (assetLibrary.Levels.Count > 0)
                {
                    if (_loading != null) { _loading.Finish(); _loading = null; }
                    InitMechanicalUiRig();
                    if (_mechanicalUiRig != null && _mechanicalUiRig.IsBuilt)
                    {
                        ShowMainMenu();
                    }
                    else
                    {
                        LoadLevel(0);
                    }
                }
                else
                {
                    _waitingForCogsData = true;
                    if (titleText != null) titleText.text = "Cogs VR Setup";
                    if (statusText != null) statusText.text = "Failed to load levelInfo.txt from Cogs_Data. Press Retry.";
                    ShowSetupFailure("Failed to load levelInfo.txt from Cogs_Data. Press Retry.");
                    if (_resetBtnLabel != null) _resetBtnLabel.text = "Retry";
                }
            });
        }

        private void InitMechanicalUiRig()
        {
            if (_mechanicalUiRig == null)
                _mechanicalUiRig = FindObjectOfType<CogsMechanicalUiRig>();
            if (_mechanicalUiRig == null)
            {
                var rigGo = new GameObject("CogsMechanicalUiRig");
                _mechanicalUiRig = rigGo.AddComponent<CogsMechanicalUiRig>();
            }
            if (_mechanicalUiRig.BuildFromLibrary(assetLibrary) && _menu == null)
            {
                _menu = _mechanicalUiRig.gameObject.AddComponent<CogsMenuController>();
                if (!_menu.Init(_mechanicalUiRig, assetLibrary, this, puzzleBoard))
                {
                    Destroy(_menu);
                    _menu = null;
                }
            }
        }

        private CogVRLoadingPanel _loading;

        private void ShowSetupFailure(string message)
        {
            if (_loading != null) _loading.ShowError(message);
            CogVREnvironment.ShowSetupPanel();   // its Retry button starts the import again
        }

        public void ShowMainMenu()
        {
            CogVRBackdrop.ShowForMenu(assetLibrary);
            if (puzzleBoard != null)
            {
                puzzleBoard.StopAutoSolver();
                puzzleBoard.StopTargetTuneSample();
                puzzleBoard.gameObject.SetActive(false);
            }
            if (MenuActive)
                _menu.StartMenu();
            if (titleText != null) titleText.text = "Cogs VR";
            if (statusText != null) statusText.text = "Choose a mode on the Cogs machine to start.";
        }

        // ---- called by CogsMenuController

        /// <summary>Shows the board and loads a level (menu "Play").</summary>
        public void BeginLevel(int levelIndex)
        {
            if (puzzleBoard != null && !puzzleBoard.gameObject.activeSelf)
                puzzleBoard.gameObject.SetActive(true);
            LoadLevel(levelIndex);
        }

        /// <summary>Reloads the current level from the start (menu "Retry").</summary>
        public void RetryLevel()
        {
            BeginLevel(_currentLevelIndex);
        }

        /// <summary>Stops the solver and tune and hides the board (menu "Quit level", or after a result).</summary>
        public void AbortLevel()
        {
            if (puzzleBoard == null) return;
            if (puzzleBoard.gameObject.activeSelf)
            {
                puzzleBoard.StopAutoSolver();
                puzzleBoard.StopTargetTuneSample();
            }
            puzzleBoard.gameObject.SetActive(false);
        }

        /// <summary>Pause hides the board, which also stops its clock; unpause brings it back as it was.</summary>
        public void SetBoardPaused(bool paused)
        {
            if (puzzleBoard == null) return;
            if (paused && puzzleBoard.gameObject.activeSelf)
                puzzleBoard.StopTargetTuneSample();
            puzzleBoard.gameObject.SetActive(!paused);
        }

        private void EnsureHudButtons()
        {
            if (titleText == null) return;
            Transform panel = titleText.transform.parent;
            if (panel == null) return;

            Transform prevTf = panel.Find("PrevBtn");
            Transform resetTf = panel.Find("ResetBtn");
            Transform nextTf = panel.Find("NextBtn");
            Transform solveTf = panel.Find("SolveBtn");
            if (resetTf == null) return;

            // Reflow Prev, Reset, Solve, Next evenly across the 420px HUD panel
            if (prevTf is RectTransform prevRt)
            {
                prevRt.anchoredPosition = new Vector2(-144f, -112f);
                prevRt.sizeDelta = new Vector2(86f, 36f);
            }
            if (resetTf is RectTransform resetRt)
            {
                resetRt.anchoredPosition = new Vector2(-48f, -112f);
                resetRt.sizeDelta = new Vector2(86f, 36f);
            }
            _resetBtnLabel = resetTf.GetComponentInChildren<TMP_Text>();
            if (nextTf is RectTransform nextRt)
            {
                nextRt.anchoredPosition = new Vector2(144f, -112f);
                nextRt.sizeDelta = new Vector2(86f, 36f);
            }

            if (solveTf == null)
            {
                GameObject solveGo = Instantiate(resetTf.gameObject, panel);
                solveGo.name = "SolveBtn";
                solveTf = solveGo.transform;
            }
            if (solveTf is RectTransform solveRt)
            {
                solveRt.anchoredPosition = new Vector2(48f, -112f);
                solveRt.sizeDelta = new Vector2(86f, 36f);
            }
            _solveBtnLabel = solveTf.GetComponentInChildren<TMP_Text>();
            _solveBtnImage = solveTf.GetComponent<UnityEngine.UI.Image>();
            if (_solveBtnLabel != null) _solveBtnLabel.text = "Solve";

            var solveBtn = solveTf.GetComponent<UnityEngine.UI.Button>();
            if (solveBtn != null)
            {
                solveBtn.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                solveBtn.onClick.AddListener(SolvePuzzle);
            }

            // Keep Status text cleanly above the optional Play Tune button
            if (statusText != null && statusText.transform is RectTransform statusRt)
            {
                statusRt.anchoredPosition = new Vector2(0f, -4f);
                statusRt.sizeDelta = new Vector2(374f, 88f);
            }

            Transform tuneTf = panel.Find("PlayTuneBtn");
            if (tuneTf == null)
            {
                GameObject tuneGo = Instantiate(resetTf.gameObject, panel);
                tuneGo.name = "PlayTuneBtn";
                tuneTf = tuneGo.transform;
            }
            _playTuneBtnGo = tuneTf.gameObject;
            if (tuneTf is RectTransform tuneRt)
            {
                tuneRt.anchoredPosition = new Vector2(0f, -68f);
                tuneRt.sizeDelta = new Vector2(158f, 32f);
            }
            var tuneImg = tuneTf.GetComponent<UnityEngine.UI.Image>();
            if (tuneImg != null) tuneImg.color = TuneButtonColor;

            _playTuneBtnLabel = tuneTf.GetComponentInChildren<TMP_Text>();
            if (_playTuneBtnLabel != null)
            {
                _playTuneBtnLabel.text = "Play Tune";
                _playTuneBtnLabel.fontSize = 16f;
            }

            var tuneBtn = tuneTf.GetComponent<UnityEngine.UI.Button>();
            if (tuneBtn != null)
            {
                tuneBtn.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                tuneBtn.onClick.AddListener(PlayTuneSample);
            }
            _playTuneBtnGo.SetActive(false);
        }

        public void LoadLevel(int index)
        {
            if (assetLibrary == null || assetLibrary.Levels.Count == 0)
                return;

            if (puzzleBoard != null && !puzzleBoard.gameObject.activeSelf)
                puzzleBoard.gameObject.SetActive(true);

            _currentLevelIndex = Mathf.Clamp(index, 0, assetLibrary.Levels.Count - 1);
            int gen = ++_loadGeneration;
            _lastShownMoves = -1;
            _lastShownSec = -1;
            var entry = assetLibrary.Levels[_currentLevelIndex];

            if (titleText != null) titleText.text = $"{entry.Id}. {entry.Title}";
            if (statusText != null)
                statusText.text = (entry.HintText ?? string.Empty).Replace(" _ ", " [Play Tune] ");
            RefreshHudTargets(entry);

            StartCoroutine(assetLibrary.LoadPuzzle(entry.PuzzlePath, puzzle =>
            {
                if (gen != _loadGeneration)
                    return;
                if (puzzle != null && puzzleBoard != null)
                {
                    // A generated puzzle has its own pieces and scrambles once they have been made;
                    // until then it is built as the original (out of sight) for the generator.
                    var rec = entry.Generated;
                    int kind = (int)PuzzleBoard.ScrambleChoice;
                    bool generate = rec != null && !rec.HasScramble(kind);
                    if (rec != null && !generate)
                    {
                        CogsGeneratedPuzzles.ApplyPieces(puzzle, rec.pieces);
                        ApplyGeneratedScrambles(puzzle, rec);
                    }
                    puzzleBoard.BuildPuzzle(puzzle);
                    CogVRBackdrop.Show(assetLibrary, puzzle.Background);
                    if (generate)
                    {
                        // First time in this mode: make it now, behind the closed iris.
                        StartCoroutine(GenerateThenReveal(entry, rec, puzzle, kind, gen));
                        return;
                    }
                    FinishLevelBuilt();
                }
            }));
        }

        private void FinishLevelBuilt()
        {
            if (_playTuneBtnGo != null)
                _playTuneBtnGo.SetActive(puzzleBoard.HasTargetTune);
            if (boxManipulator != null) boxManipulator.ResetPoseToDistance(1.0f);
            if (MenuActive) _menu.OnLevelBuilt();
        }

        private const float PreparingPanelDistance = 0.8f;

        /// <summary>True while a generated puzzle's scramble is being made (before the iris opens).</summary>
        public bool IsPreparingLevel { get; private set; }

        private static void ApplyGeneratedScrambles(PuzzleData puzzle, GeneratedPuzzleRecord rec)
        {
            int n = puzzle.Tiles.Count;
            if (rec.scramble != null && rec.scramble.Length == n) puzzle.Scramble = new List<int>(rec.scramble);
            if (rec.scrambleTime != null && rec.scrambleTime.Length == n) puzzle.ScrambleTime = new List<int>(rec.scrambleTime);
            if (rec.scrambleMoves != null && rec.scrambleMoves.Length == n) puzzle.ScrambleMoves = new List<int>(rec.scrambleMoves);
        }

        /// <summary>
        /// The template is built (hidden) with its own scramble for this mode; the board picks the
        /// piece swaps (the first time) and makes a new scramble about as hard, both are kept, and
        /// the puzzle is rebuilt from them.
        /// </summary>
        private System.Collections.IEnumerator GenerateThenReveal(LevelEntry entry, GeneratedPuzzleRecord rec, PuzzleData puzzle, int kind, int gen)
        {
            IsPreparingLevel = true;
            if (MenuActive) _menu.HideBoardWhilePreparing();
            // Nearer than usual, so it shows in front of the closed iris.
            var panel = CogVRLoadingPanel.Create(PreparingPanelDistance);
            panel.SetTitle("New Puzzle");
            panel.Report($"Winding up {entry.Title}...", 0f);
            bool choosePieces = !rec.PiecesDecided;
            int[] pieces = rec.pieces != null && rec.pieces.Length > 0 ? rec.pieces : null;
            int[] slots = null;
            yield return puzzleBoard.GenerateScramble(rec.seed * 7919 + kind * 104729, pieces, choosePieces,
                (p, s) => { pieces = p; slots = s; },
                p => { if (panel != null) panel.Report($"Winding up {entry.Title}...", p); });
            IsPreparingLevel = false;
            if (panel != null) panel.Finish();

            bool stillWanted = gen == _loadGeneration && puzzleBoard != null && puzzleBoard.gameObject.activeInHierarchy
                               && puzzleBoard.CurrentPuzzle == puzzle;
            if (!stillWanted) yield break;

            if (slots != null && slots.Length == puzzle.Tiles.Count)
            {
                if (choosePieces) CogsGeneratedPuzzles.SetPieces(rec, pieces);
                CogsGeneratedPuzzles.SetScramble(rec, kind, slots);
                int swapped = CogsGeneratedPuzzles.ApplyPieces(puzzle, rec.pieces);
                if (swapped > 0) Debug.Log($"[CogVR] '{entry.Title}': {swapped} pieces swapped.");
                ApplyGeneratedScrambles(puzzle, rec);
                puzzleBoard.BuildPuzzle(puzzle);
            }
            else
            {
                // Nothing kept: it is tried again next time. Play the original meanwhile.
                Debug.LogWarning($"[CogVR] Couldn't make a new layout for '{entry.Title}'; playing the original's for now.");
            }
            FinishLevelBuilt();
        }

        private void RefreshHudTargets(LevelEntry entry)
        {
            if (clockHud == null || entry == null) return;
            string movesKey = $"CogVR_BestMoves_{entry.Id}";
            string timeKey = $"CogVR_BestTime_{entry.Id}";
            int bestMoves = PlayerPrefs.HasKey(movesKey) ? PlayerPrefs.GetInt(movesKey, -1) : -1;
            float bestTime = PlayerPrefs.HasKey(timeKey) ? PlayerPrefs.GetFloat(timeKey, -1f) : -1f;
            clockHud.SetLevelTargets(entry, bestMoves, bestTime);
        }

        public void RestartLevel()
        {
            PlayButtonSfx();
            if (_waitingForCogsData && assetLibrary != null)
            {
                StartCoroutine(BootstrapAssetsAndStart());
                return;
            }
            LoadLevel(_currentLevelIndex);
        }
        public void NextLevel() { PlayButtonSfx(); LoadLevel(_currentLevelIndex + 1); }
        public void PreviousLevel() { PlayButtonSfx(); LoadLevel(_currentLevelIndex - 1); }

        public void SolvePuzzle()
        {
            PlayButtonSfx();
            if (puzzleBoard == null) return;
            if (puzzleBoard.IsAutoSolving)
            {
                puzzleBoard.StopAutoSolver();
                if (statusText != null && !puzzleBoard.IsSolved)
                    statusText.text = "Auto-solver stopped. Solve from here, or press Reset to record a high score.";
            }
            else
            {
                puzzleBoard.SolvePuzzleForTesting();
            }
        }

        public void PlayTuneSample()
        {
            PlayButtonSfx();
            if (puzzleBoard != null)
                puzzleBoard.PlayTargetTuneSample();
        }

        private void HandleAutoSolveStateChanged(bool isSolving)
        {
            if (_solveBtnLabel != null)
                _solveBtnLabel.text = isSolving ? "Stop" : "Solve";
            if (_solveBtnImage != null)
                _solveBtnImage.color = isSolving ? StopButtonColor : DefaultButtonColor;
        }

        private void HandleTuneSampleStateChanged(bool isPlaying)
        {
            if (_playTuneBtnLabel != null)
                _playTuneBtnLabel.text = isPlaying ? "Stop Tune" : "Play Tune";
        }

        private void PlayButtonSfx()
        {
            var clip = assetLibrary != null ? assetLibrary.ResolveAudio("buttonPress") : null;
            if (clip != null && _uiAudioSource != null) _uiAudioSource.PlayOneShot(clip, 0.7f * PuzzleBoard.FxVolume);
        }

        private void HandleMovesChanged(int moves)
        {
            if (movesText != null)
            {
                int sec = puzzleBoard != null ? Mathf.FloorToInt(puzzleBoard.ElapsedTime) : 0;
                _lastShownMoves = moves;
                _lastShownSec = sec;
                movesText.text = $"Moves: {moves}   |   Time: {sec / 60:00}:{sec % 60:00}";
            }
        }

        private void Update()
        {
            if (puzzleBoard != null && !puzzleBoard.IsSolved)
            {
                int sec = Mathf.FloorToInt(puzzleBoard.ElapsedTime);
                int moves = puzzleBoard.MoveCount;
                if (movesText != null && (sec != _lastShownSec || moves != _lastShownMoves))
                {
                    _lastShownSec = sec;
                    _lastShownMoves = moves;
                    movesText.text = $"Moves: {moves}   |   Time: {sec / 60:00}:{sec % 60:00}";
                }
                if (clockHud != null)
                    clockHud.UpdateClock(puzzleBoard.ElapsedTime, moves);
            }
        }

        private void HandlePuzzleSolved()
        {
            // The menu reads the previous bests for its debrief, so it hears about the solve
            // before the new results are saved below.
            bool menu = MenuActive;
            bool solverUsed = puzzleBoard != null && puzzleBoard.WasSolverUsed && !solverRunsCount;
            if (menu && puzzleBoard != null)
                _menu.NotifySolved(_currentLevelIndex, puzzleBoard.MoveCount, puzzleBoard.ElapsedTime, solverUsed);

            if (solverUsed)
            {
                if (statusText != null)
                    statusText.text = "Solved (Auto-Solver used — high score not recorded). Press Next to continue.";
                return;
            }

            string award = "Solved";
            string awardClipName = "awardChimeBronze";
            if (assetLibrary != null && _currentLevelIndex >= 0 && _currentLevelIndex < assetLibrary.Levels.Count && puzzleBoard != null)
            {
                var entry = assetLibrary.Levels[_currentLevelIndex];
                int moves = puzzleBoard.MoveCount;
                float elapsed = puzzleBoard.ElapsedTime;

                if (moves <= entry.MoveGold && elapsed <= entry.TimeGold)
                {
                    award = "GOLD!";
                    awardClipName = "awardChimeGold";
                }
                else if (moves <= entry.MoveSilver && elapsed <= entry.TimeSilver)
                {
                    award = "SILVER!";
                    awardClipName = "awardChimeSilver";
                }
                else
                {
                    award = "BRONZE!";
                    awardClipName = "awardChimeBronze";
                }

                // Challenge runs keep their own records (CogsProgress); only Inventor mode sets these.
                if (menu && _menu.Mode != CogsGameMode.Basic)
                    return;

                // Persist legitimate player high scores per level
                string movesKey = $"CogVR_BestMoves_{entry.Id}";
                string timeKey = $"CogVR_BestTime_{entry.Id}";
                bool improved = false;
                if (!PlayerPrefs.HasKey(movesKey) || moves < PlayerPrefs.GetInt(movesKey))
                {
                    PlayerPrefs.SetInt(movesKey, moves);
                    improved = true;
                }
                if (!PlayerPrefs.HasKey(timeKey) || elapsed < PlayerPrefs.GetFloat(timeKey))
                {
                    PlayerPrefs.SetFloat(timeKey, elapsed);
                    improved = true;
                }
                if (improved)
                {
                    PlayerPrefs.Save();
                    RefreshHudTargets(entry);
                }

                // With the mechanical menu the debrief plays its own award chimes.
                var clip = menu ? null : assetLibrary.ResolveAudio(awardClipName);
                if (clip != null && _uiAudioSource != null) _uiAudioSource.PlayOneShot(clip, 0.8f * PuzzleBoard.FxVolume);
            }

            if (statusText != null)
                statusText.text = $"{award} Press Next Level to continue.";
        }
    }
}
