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
        [Tooltip("Which controller model to show. Auto matches the headset; pick one to try controllers you don't have (can be changed while playing).")]
        [SerializeField] private CogVRControllerModel controllerModel = CogVRControllerModel.Auto;
        public bool ShowSolveButton => showSolveButton;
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
                    puzzleBoard.BuildPuzzle(puzzle);
                    CogVRBackdrop.Show(assetLibrary, puzzle.Background);
                    if (_playTuneBtnGo != null)
                        _playTuneBtnGo.SetActive(puzzleBoard.HasTargetTune);
                    if (boxManipulator != null) boxManipulator.ResetPoseToDistance(1.0f);
                    if (MenuActive) _menu.OnLevelBuilt();
                }
            }));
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
