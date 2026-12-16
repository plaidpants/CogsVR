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

        private static readonly Color DefaultButtonColor = new Color(0.55f, 0.38f, 0.18f, 1f);
        private static readonly Color StopButtonColor = new Color(0.72f, 0.24f, 0.18f, 1f);
        private static readonly Color TuneButtonColor = new Color(0.26f, 0.45f, 0.52f, 1f);

        private void Awake()
        {
            Application.runInBackground = true;
            _uiAudioSource = gameObject.AddComponent<AudioSource>();
            _uiAudioSource.spatialBlend = 0f;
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

            bool ready = false;
            string errMsg = null;
            yield return assetLibrary.EnsureAssetsReady(
                status => { if (statusText != null) statusText.text = status; },
                (ok, msg) => { ready = ok; errMsg = msg; });

            if (!ready)
            {
                _waitingForCogsData = true;
                if (titleText != null) titleText.text = "Cogs VR Setup";
                if (statusText != null) statusText.text = errMsg;
                if (_resetBtnLabel != null) _resetBtnLabel.text = "Retry";
                yield break;
            }

            if (_resetBtnLabel != null) _resetBtnLabel.text = "Reset";
            yield return assetLibrary.LoadLevelCatalog(() =>
            {
                if (assetLibrary.Levels.Count > 0)
                {
                    LoadLevel(0);
                }
                else
                {
                    _waitingForCogsData = true;
                    if (titleText != null) titleText.text = "Cogs VR Setup";
                    if (statusText != null) statusText.text = "Failed to load levelInfo.txt from Cogs_Data. Press Retry.";
                    if (_resetBtnLabel != null) _resetBtnLabel.text = "Retry";
                }
            });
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
                    if (_playTuneBtnGo != null)
                        _playTuneBtnGo.SetActive(puzzleBoard.HasTargetTune);
                    if (boxManipulator != null) boxManipulator.ResetPoseToDistance(1.0f);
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
            if (clip != null && _uiAudioSource != null) _uiAudioSource.PlayOneShot(clip, 0.7f);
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
            if (puzzleBoard != null && puzzleBoard.WasSolverUsed)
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

                var clip = assetLibrary.ResolveAudio(awardClipName);
                if (clip != null && _uiAudioSource != null) _uiAudioSource.PlayOneShot(clip, 0.8f);
            }

            if (statusText != null)
                statusText.text = $"{award} Press Next Level to continue.";
        }
    }
}
