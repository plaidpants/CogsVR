using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CogVR.CogsData;
using CogVR.VR;
using UnityEngine;

namespace CogVR.Simulation
{
    public enum SlideDirection
    {
        Left = 0,
        Right = 1,
        Up = 2,
        Down = 3
    }

    /// <summary>
    /// Builds and simulates a Cogs puzzle board in 3D space at VR tabletop scale.
    /// Supports flat boards, 3D cubes, multi-tile sliding, and gear speed propagation.
    /// </summary>
    public class PuzzleBoard : MonoBehaviour
    {
        [Header("VR Scale & Layout")]
        [Tooltip("Meters per Cogs board unit (0.14m = ~56cm for a 4x4 board).")]
        [SerializeField] private float tileScale = 0.14f;

        [Header("Audio")]
        [SerializeField] private AudioClip slideClip;
        [SerializeField] private AudioClip solveClip;

        public PuzzleData CurrentPuzzle { get; private set; }
        public int MoveCount { get; private set; }
        public float ElapsedTime { get; private set; }
        public bool IsSolved { get; private set; }
        public bool IsAutoSolving => _solveCoroutine != null;
        public bool WasSolverUsed { get; private set; }
        public bool IsPlayingTuneSample => _tuneSampleCoroutine != null;
        public bool HasTargetTune => BuildTargetTuneNotes().Count > 1;

        public event Action<int> OnMoveCountChanged;
        public event Action OnPuzzleSolved;
        public event Action<bool> OnAutoSolveStateChanged;
        public event Action<bool> OnTuneSampleStateChanged;

        /// <summary>Raised with the chime's sound id each time a chime rings (play or preview).</summary>
        public event Action<int> OnChimeStruck;

        /// <summary>Music for play, chosen by the menu (e.g. "ambient1", or "TimeMode" for time challenges).</summary>
        public static string PreferredMusic;

        /// <summary>Which starting layout the next board uses: the normal one or a challenge's.</summary>
        public enum ScrambleKind { Normal, Time, Moves }
        public static ScrambleKind ScrambleChoice = ScrambleKind.Normal;
        public const int MovesChallengeLimit = 10;

        /// <summary>While true (e.g. the headset's system menu is open) the puzzle clock doesn't run.</summary>
        public static bool ClockPaused;

        /// <summary>Set by the menu while the puzzle is behind the iris (starting, paused): no clock, no moves.</summary>
        public static bool ClockHeld;

        /// <summary>How many chimes the tune uses (the HUD shows one indicator tab for each, up to 6).</summary>
        public int TuneChimeCount
        {
            get
            {
                // Like the original: the highest SOUNDID among the chimes named by the "tune"
                // finish conditions, plus one. Read from the puzzle data, where the condition's
                // tile number indexes the puzzle's own tile list.
                if (CurrentPuzzle == null) return 0;
                int max = -1;
                foreach (var fc in CurrentPuzzle.FinishConditions)
                {
                    if (!fc.Type.Equals("tune", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fc.Tile < 0 || fc.Tile >= CurrentPuzzle.Tiles.Count) continue;
                    foreach (var g in CurrentPuzzle.Tiles[fc.Tile].Gadgets)
                        if (g.Type != null && g.Type.Equals("chime", StringComparison.OrdinalIgnoreCase))
                            max = Mathf.Max(max, g.GetInt("SOUNDID", 0));
                }
                return Mathf.Clamp(max + 1, 0, 6);
            }
        }

        private readonly Dictionary<int, TileInstance> _slotOccupants = new Dictionary<int, TileInstance>();
        private readonly Dictionary<int, int> _slotParity = new Dictionary<int, int>();
        private readonly List<TileInstance> _allTiles = new List<TileInstance>();
        private readonly Dictionary<(TileInstance tile, int layer, int dir), (GameObject go, int color, bool isJet)> _emitterMap
            = new Dictionary<(TileInstance, int, int), (GameObject, int, bool)>();
        private readonly List<(Transform tf, Quaternion baseRot, int teeth)> _splitGearParts
            = new List<(Transform, Quaternion, int)>();
        private float _solvedSpinAngleDeg;
        private float _solvedSpinElapsed;
        private AudioSource _uiAudioSource;
        private AudioSource _gearLoopSource;
        private AudioSource _musicSource;
        private const float MusicBaseVolume = 0.22f;

        /// <summary>Music dial (0-1) from the Options menu (CogsMenuController), applied every frame.</summary>
        public static float MusicVolumeScale = 1f;

        /// <summary>
        /// Effects dial (0-1) from the Options menu. Every sound other than the music is scaled by it
        /// where it is played, so the two dials are independent (the listener stays at full volume).
        /// </summary>
        public static float FxVolume = 1f;
        private AudioClip[] _steamLoopClips;
        private AudioClip _fireLoopClip;
        private AudioClip[] _slideClips;
        private AudioClip[] _gearConnectClips;
        private AudioClip[] _pipeConnectClips;
        private AudioClip[] _chimeClips;
        private readonly AudioSource[] _sfxPool = new AudioSource[8];
        private int _sfxPoolCursor;
        private readonly int[] _nbScratch = new int[4];
        private List<TuneRequirement> _cachedTuneReqs;
        private readonly List<HammerNode> _cachedAllHammers = new List<HammerNode>();
        private CancellationTokenSource _solveCts;
        private bool _searchRunning;   // the background search is reading its board copy: player slides wait
        private AudioClip _noChimeClip;
        private AudioClip _inflateClip;
        private AudioClip _deflateClip;
        private AudioClip _jackPopClip;
        private AudioClip _rocketIgniteClip;
        private AudioClip _ambient0Clip;
        private AudioClip _ambient1Clip;
        private int _puzzleBuildIndex;

        private bool _hasPropeller;
        private bool _hasBalloon;
        private bool _hasSpinner;
        private bool _hasRocket;
        private bool _hasAnyChime;
        private float _solvedElapsed;
        private float _rocketLiftSpeed;
        private Vector3 _rocketVibratePrev;
        private float _scrollerOffset;
        private readonly List<Material> _scrollerMaterials = new List<Material>();
        private int _lastFireLeakCount;
        private Transform _jackTransform;
        private Vector3 _jackBaseLocalPos;
        private Transform _boxTopTransform;
        private Quaternion _boxTopBaseLocalRot;
        private float _jackAnimTime;
        private Vector3 _initialBoardPos;
        private float _lastMoveTime;
        private float _lastAnyBellStrikeTime = -999f;
        private int _lastLeakCount;
        private Coroutine _solveCoroutine;
        private Coroutine _tuneSampleCoroutine;
        private readonly Dictionary<TileInstance, float> _bellStrikeTimes = new Dictionary<TileInstance, float>();

        private void Awake()
        {
            _uiAudioSource = GetComponent<AudioSource>();
            if (_uiAudioSource == null)
                _uiAudioSource = gameObject.AddComponent<AudioSource>();
            _uiAudioSource.spatialBlend = 0f;
            _initialBoardPos = transform.position;
        }

        private void Start()
        {
            _musicSource = gameObject.AddComponent<AudioSource>();
            _musicSource.loop = true;
            _musicSource.spatialBlend = 0f;
            _musicSource.volume = MusicBaseVolume;

            var gearLoopGo = new GameObject("GearLoopAudio");
            gearLoopGo.transform.SetParent(transform, false);
            _gearLoopSource = gearLoopGo.AddComponent<AudioSource>();
            _gearLoopSource.loop = true;
            _gearLoopSource.spatialBlend = 1.0f;
            _gearLoopSource.dopplerLevel = 0f;
            _gearLoopSource.minDistance = 0.25f;
            _gearLoopSource.maxDistance = 4.0f;
            _gearLoopSource.volume = 0f;

            RefreshAudioClipsFromLibrary();

            if (CogsAssetLibrary.Instance != null)
                CogsAssetLibrary.Instance.OnAssetsLoaded += RefreshAudioClipsFromLibrary;
        }

        /// <summary>True while the unsolved machine is paused or held: gears don't turn (TileInstance).</summary>
        public static bool MachineFrozen { get; private set; }

        private void OnDisable()
        {
            // A disabled board loses its coroutines: stop the solver properly so it can't stay "running".
            if (_solveCoroutine != null || _solveCts != null) StopAutoSolver();
            CancelGenerateScramble();
            MachineFrozen = false;
        }

        private void OnDestroy()
        {
            StopAutoSolver();
            if (CogsAssetLibrary.Instance != null)
                CogsAssetLibrary.Instance.OnAssetsLoaded -= RefreshAudioClipsFromLibrary;
        }

        public void RefreshAudioClipsFromLibrary()
        {
            var assets = CogsAssetLibrary.Instance;
            _slideClips = ResolveClipSet(assets, new[] { "slide01", "slide02", "slide03" }, ProceduralAudio.CreateSlideClick());
            _gearConnectClips = ResolveClipSet(assets, new[] { "gearConnectFront1", "gearConnectFront2", "gearConnectFront3" }, _slideClips[0]);
            _pipeConnectClips = ResolveClipSet(assets, new[] { "pipeConnectFront1", "pipeConnectFront2", "pipeConnectFront3" }, _slideClips[0]);

            var importedSolve = assets != null ? assets.ResolveAudio("puzzleDone") : null;
            if (importedSolve != null)
                solveClip = importedSolve;
            else if (solveClip == null)
                solveClip = ProceduralAudio.CreateVictoryChord();

            _noChimeClip = assets != null ? assets.ResolveAudio("nochime") : null;
            _inflateClip = assets != null ? assets.ResolveAudio("inflate") : null;
            _deflateClip = assets != null ? assets.ResolveAudio("deflate") : null;
            _jackPopClip = assets != null ? assets.ResolveAudio("jack_in_box_withpop") : null;
            _rocketIgniteClip = assets != null ? assets.ResolveAudio("rocketIgnite") : null;
            _ambient0Clip = assets != null ? assets.ResolveAudio("ambient0") : null;
            _ambient1Clip = assets != null ? assets.ResolveAudio("ambient1") : null;

            if (_gearLoopSource != null)
            {
                _gearLoopSource.clip = (assets != null ? assets.ResolveAudio("gear1", "gear2", "gear3") : null) ?? ProceduralAudio.CreateGearLoop();
                if (!_gearLoopSource.isPlaying && _gearLoopSource.clip != null)
                    _gearLoopSource.Play();
            }

            _steamLoopClips = ResolveClipSet(assets, new[] { "hiss01", "hiss02", "hiss03" }, ProceduralAudio.CreateSteamLoop());
            _fireLoopClip = assets != null ? assets.ResolveAudio("fire", "rocketIgnite") : null;

            _chimeClips = new[]
            {
                (assets != null ? assets.ResolveAudio("chime-low-c") : null) ?? ProceduralAudio.CreateChimeBell(523.25f),
                (assets != null ? assets.ResolveAudio("chime-low-e") : null) ?? ProceduralAudio.CreateChimeBell(587.33f),
                (assets != null ? assets.ResolveAudio("chime-low-f") : null) ?? ProceduralAudio.CreateChimeBell(659.25f),
                (assets != null ? assets.ResolveAudio("chime-low-g") : null) ?? ProceduralAudio.CreateChimeBell(783.99f)
            };

            UpdateBackgroundMusic();
        }

        private static AudioClip[] ResolveClipSet(CogsAssetLibrary assets, string[] names, AudioClip fallback)
        {
            var list = new List<AudioClip>();
            if (assets != null)
            {
                foreach (string n in names)
                {
                    var c = assets.ResolveAudio(n);
                    if (c != null) list.Add(c);
                }
            }
            if (list.Count == 0 && fallback != null) list.Add(fallback);
            return list.ToArray();
        }

        private void Update()
        {
            if (_musicSource != null)
                _musicSource.volume = Mathf.Clamp01(MusicBaseVolume * MusicVolumeScale);

            // Paused (Quest system menu) or held behind the iris: the machine stands still, so
            // no chime rings behind the closed iris and nothing can finish while paused.
            MachineFrozen = CurrentPuzzle != null && !IsSolved && (ClockPaused || ClockHeld);
            if (CurrentPuzzle != null && !IsSolved && !MachineFrozen)
            {
                ElapsedTime += Time.deltaTime;
                UpdateHammerStrikes();
                CheckFinishConditions(_lastLeakCount);
            }
            else if (CurrentPuzzle != null && IsSolved && _hasAnyChime)
            {
                UpdateHammerStrikes();
            }

            if (IsSolved)
            {
                _solvedElapsed += Time.deltaTime;
            }

            if (IsSolved && _hasPropeller && !_hasBalloon)
            {
                float propRamp = Mathf.Clamp01(_solvedElapsed / 0.8f);
                transform.position += Vector3.up * (Time.deltaTime * 0.35f * propRamp);
                transform.Rotate(Vector3.up, Time.deltaTime * 45f * propRamp, Space.World);
            }
            if (IsSolved && _hasBalloon)
            {
                // Wait until all pressurized balloons finish inflating (plus brief settle) before floating away
                if (_solvedElapsed >= 0.90f && AreAllBalloonsInflated())
                {
                    if (_balloonsReadyAt < 0f)
                    {
                        _balloonsReadyAt = _solvedElapsed;
                        _balloonLiftNeeded = MeasureBoardHeight() + 0.5f;
                    }
                    float floatRamp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_solvedElapsed - 0.90f) / 1.0f));
                    transform.position += Vector3.up * (Time.deltaTime * BalloonRiseSpeed * floatRamp);
                    if (_hasPropeller)
                        transform.Rotate(Vector3.up, Time.deltaTime * 45f * floatRamp, Space.World);
                }
            }
            if (IsSolved && _hasRocket)
            {
                // Rocket ignition rumble (0.25s..2.2s), followed by accelerating liftoff
                transform.position -= _rocketVibratePrev;
                _rocketVibratePrev = Vector3.zero;
                if (_solvedElapsed >= 0.25f && _solvedElapsed <= 2.3f)
                {
                    float vibAmp = 0.0035f * Mathf.Sin(Mathf.Clamp01((_solvedElapsed - 0.25f) / 2.05f) * Mathf.PI);
                    _rocketVibratePrev = new Vector3(
                        Mathf.Sin(_solvedElapsed * 67f) * vibAmp,
                        Mathf.Cos(_solvedElapsed * 53f) * vibAmp * 0.5f,
                        Mathf.Sin(_solvedElapsed * 79f) * vibAmp);
                    transform.position += _rocketVibratePrev;
                }
                if (_solvedElapsed >= 1.15f)
                {
                    _rocketLiftSpeed += Time.deltaTime * 0.60f;
                    transform.position += transform.up * (_rocketLiftSpeed * Time.deltaTime);
                }
            }
            if (IsSolved && _hasSpinner)
            {
                // Smoothly spin up clockwise to a comfortable, steady speed matching tangential nozzle thrust
                float spinnerSpeed = Mathf.SmoothStep(0f, 28f, Mathf.Clamp01(_solvedElapsed / 1.5f));
                transform.Rotate(Vector3.forward, -Time.deltaTime * spinnerSpeed, Space.Self);
            }
            if (IsSolved && _scrollerMaterials.Count > 0 && _solvedElapsed >= 0.80f)
            {
                float scrollRamp = Mathf.Clamp01((_solvedElapsed - 0.80f) / 1.0f);
                _scrollerOffset = Mathf.Repeat(_scrollerOffset + Time.deltaTime * 0.030f * scrollRamp, 1f);
                foreach (var sm in _scrollerMaterials)
                {
                    if (sm == null) continue;
                    sm.mainTextureOffset = new Vector2(0f, _scrollerOffset);
                    if (sm.HasProperty("_BaseMap"))
                        sm.SetTextureOffset("_BaseMap", new Vector2(0f, _scrollerOffset));
                    if (sm.HasProperty("_BumpMap"))
                        sm.SetTextureOffset("_BumpMap", new Vector2(0f, Mathf.Repeat(_scrollerOffset * 4f, 1f)));
                }
            }
            if (IsSolved && _splitGearParts.Count > 0)
            {
                _solvedSpinElapsed += Time.deltaTime;
                if (_solvedSpinElapsed > 0.18f)
                {
                    float ramp = Mathf.Clamp01((_solvedSpinElapsed - 0.18f) / 0.8f);
                    _solvedSpinAngleDeg += ramp * 45f * Time.deltaTime;
                    foreach (var (tf, baseRot, teeth) in _splitGearParts)
                    {
                        if (tf == null) continue;
                        float ratio = teeth == 20 ? 1f : -(20f / Mathf.Max(1, teeth));
                        tf.localRotation = Quaternion.AngleAxis(_solvedSpinAngleDeg * ratio, Vector3.up) * baseRot;
                    }
                    if (_gearLoopSource != null)
                    {
                        _gearLoopSource.transform.position = transform.position;
                        _gearLoopSource.volume = 0.28f * ramp * FxVolume;
                    }
                }
            }
            if (IsSolved && _jackTransform != null)
            {
                _jackAnimTime += Time.deltaTime;
                float popDelay = JackPopDelay;
                if (_jackAnimTime >= popDelay)
                {
                    float t = Mathf.Clamp01((_jackAnimTime - popDelay) / 0.40f);
                    float bounce = Mathf.Sin(t * Mathf.PI * 0.5f) + Mathf.Sin(t * Mathf.PI * 2.5f) * 0.14f * (1f - t);
                    _jackTransform.localPosition = _jackBaseLocalPos + new Vector3(0f, bounce * 1.4f * tileScale, 0f);
                    if (_boxTopTransform != null)
                        _boxTopTransform.localRotation = _boxTopBaseLocalRot * Quaternion.Euler(-95f * Mathf.Clamp01(t * 2.2f), 0f, 0f);
                }
            }
        }

        public void BuildPuzzle(PuzzleData puzzle)
        {
            StopAutoSolver();
            CancelGenerateScramble();
            StopTargetTuneSample();
            ClearBoard();
            CurrentPuzzle = puzzle;
            MoveCount = 0;
            ElapsedTime = 0f;
            IsSolved = false;
            WasSolverUsed = false;
            _balloonsReadyAt = -1f;
            _hasPropeller = false;
            _hasBalloon = false;
            _hasSpinner = false;
            _hasRocket = false;
            _hasAnyChime = false;
            _solvedElapsed = 0f;
            _rocketLiftSpeed = 0f;
            _rocketVibratePrev = Vector3.zero;
            _scrollerOffset = 0f;
            _jackTransform = null;
            _boxTopTransform = null;
            _jackAnimTime = 0f;
            _solvedSpinAngleDeg = 0f;
            _solvedSpinElapsed = 0f;
            _splitGearParts.Clear();
            _puzzleBuildIndex++;
            _lastMoveTime = Time.time;
            _lastAnyBellStrikeTime = -999f;
            _lastLeakCount = 0;
            _bellStrikeTimes.Clear();
            transform.position = _initialBoardPos;
            OnMoveCountChanged?.Invoke(MoveCount);

            if (puzzle == null) return;

            // The challenges have their own starting layouts; fall back to the normal one.
            List<int> scramble = puzzle.Scramble;
            if (ScrambleChoice == ScrambleKind.Time && puzzle.ScrambleTime != null && puzzle.ScrambleTime.Count == puzzle.Tiles.Count)
                scramble = puzzle.ScrambleTime;
            else if (ScrambleChoice == ScrambleKind.Moves && puzzle.ScrambleMoves != null && puzzle.ScrambleMoves.Count == puzzle.Tiles.Count)
                scramble = puzzle.ScrambleMoves;
            bool useScramble = scramble != null && scramble.Count == puzzle.Tiles.Count;
            for (int idx = 0; idx < puzzle.Tiles.Count; idx++)
            {
                var tileData = puzzle.Tiles[idx];
                int slotPos = useScramble ? scramble[idx] : tileData.Position;
                bool isBoundary = slotPos < 0;
                bool isEngineOrFixed = isBoundary || !HasMovableSlot(puzzle, slotPos);

                var tileGo = new GameObject(isBoundary ? "Boundary" : $"Tile_{slotPos}");
                tileGo.transform.SetParent(transform, false);

                var instance = tileGo.AddComponent<TileInstance>();
                instance.Initialize(tileData, slotPos, !isEngineOrFixed);

                if (slotPos >= 0 && slotPos < puzzle.BoardSlots.Count)
                {
                    var slot = puzzle.BoardSlots[slotPos];
                    instance.SetTargetTransform(slot.Position * tileScale, slot.Rotation, immediate: true);
                    _slotOccupants[slotPos] = instance;
                }
                else
                {
                    instance.SetTargetTransform(Vector3.zero, Quaternion.identity, immediate: true);
                }

                BuildTileVisuals(instance, tileData);

                if (instance.IsMovable)
                {
                    var col = tileGo.AddComponent<BoxCollider>();
                    col.size = new Vector3(0.92f * tileScale, 0.25f * tileScale, 0.92f * tileScale);
                    var interactor = tileGo.AddComponent<TileSlideInteractor>();
                    interactor.Bind(this, instance);
                }

                _allTiles.Add(instance);
            }

            // Align each hammer's contact angle directly with its actual 3D lever-tail tip in the driving gear's local plane
            ComputeHammer3DContactAngles();
            _cachedTuneReqs = BuildTuneRequirements();
            _cachedAllHammers.Clear();
            foreach (var t in _allTiles)
                _cachedAllHammers.AddRange(t.Hammers);

            // Initialize all gears with checkerboard half-tooth parity so stationary neighbors interlock
            InitializeGearParity();
            RecomputeSimulation(playConnectionSfx: false);
            UpdateBackgroundMusic();
        }

        private void UpdateBackgroundMusic()
        {
            if (_musicSource == null) return;
            if (_hasAnyChime)
            {
                _musicSource.Stop();
                return;
            }
            AudioClip bgm = (_puzzleBuildIndex % 2 == 0) ? _ambient0Clip : _ambient1Clip;
            if (!string.IsNullOrEmpty(PreferredMusic) && CogsAssetLibrary.Instance != null)
                bgm = CogsAssetLibrary.Instance.ResolveAudio(PreferredMusic) ?? bgm;
            if (bgm == null) bgm = _ambient0Clip ?? _ambient1Clip;
            if (bgm != null && (_musicSource.clip != bgm || !_musicSource.isPlaying))
            {
                _musicSource.clip = bgm;
                _musicSource.Play();
            }
        }

        private float _balloonsReadyAt = -1f;

        /// <summary>
        /// True once the machine's finishing show has had time to play: the jack-in-the-box
        /// popping, balloons inflating and floating off, the rocket lifting off, the propeller or
        /// spinner taking off. Plain machines get a short moment. Capped so it never hangs.
        /// </summary>
        // The mechanical pop in the jack-in-the-box sample comes about 10.5 s in (the tune plays on after).
        private float JackPopDelay => _jackPopClip != null ? Mathf.Min(10.5f, _jackPopClip.length) : 0f;

        private const float ChimeRingOnSeconds = 2f;

        /// <summary>The credits puzzles: once solved, their parchment scrolls the credits.</summary>
        public bool HasCreditsScroll => _scrollerMaterials.Count > 0;

        private const float BalloonRiseSpeed = 0.22f;   // m/s once the balloons have lifted off
        private float _balloonLiftNeeded = 1.5f;

        /// <summary>Height of the board's visible meshes (not particles), for the balloon lift-off.</summary>
        private float MeasureBoardHeight()
        {
            bool any = false;
            var b = new Bounds(transform.position, Vector3.zero);
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any ? Mathf.Clamp(b.size.y, 0.3f, 3f) : 1f;
        }

        public bool IsSolveShowFinished
        {
            get
            {
                if (!IsSolved) return false;
                float t = _solvedElapsed;
                float need = 1.2f;
                if (_jackTransform != null)
                {
                    float popDelay = JackPopDelay;
                    need = Mathf.Max(need, popDelay + 0.4f + 1.2f);
                }
                if (_hasRocket) need = Mathf.Max(need, 4.5f);
                if (_hasBalloon)
                {
                    if (_balloonsReadyAt < 0f) return false;          // still inflating
                    // Then float away until the whole board has risen clear of the iris: its own
                    // height plus a margin, at the float speed (after the one-second ramp up).
                    need = Mathf.Max(need, _balloonsReadyAt + 0.5f + _balloonLiftNeeded / BalloonRiseSpeed);
                }
                else if (_hasPropeller) need = Mathf.Max(need, 3.5f);
                if (_hasSpinner) need = Mathf.Max(need, 2.5f);
                // Let chimes ring on a little so the tune finishes before the machine goes.
                if (_allTiles.Exists(tile => tile != null && tile.HasChime)) need += ChimeRingOnSeconds;
                // Never hang (e.g. balloons that can't fill), but never cut a known show short:
                // the jack-in-the-box tune runs about 18 s before the pop.
                if (t >= Mathf.Max(9f, need)) return true;
                return t >= need;
            }
        }

        private bool AreAllBalloonsInflated()
        {
            foreach (var t in _allTiles)
            {
                if (t != null && !t.IsBalloonFullyInflated)
                    return false;
            }
            return true;
        }

        private void InitializeGearParity()
        {
            _slotParity.Clear();
            if (CurrentPuzzle == null || CurrentPuzzle.BoardSlots.Count == 0)
                return;

            var q = new Queue<int>();
            // Seed engine slots at parity=0 first so multi-engine puzzles never desynchronize engine phases
            foreach (var t in _allTiles)
            {
                if (t.IsEngine && t.CurrentSlot >= 0 && t.CurrentSlot < CurrentPuzzle.BoardSlots.Count && !_slotParity.ContainsKey(t.CurrentSlot))
                {
                    _slotParity[t.CurrentSlot] = 0;
                    q.Enqueue(t.CurrentSlot);
                }
            }
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int nextP = 1 - _slotParity[cur];
                var s = CurrentPuzzle.BoardSlots[cur];
                int[] nb = { s.Left, s.Right, s.Up, s.Down };
                foreach (int n in nb)
                {
                    if (n >= 0 && n < CurrentPuzzle.BoardSlots.Count && !_slotParity.ContainsKey(n))
                    {
                        _slotParity[n] = nextP;
                        q.Enqueue(n);
                    }
                }
            }

            for (int start = 0; start < CurrentPuzzle.BoardSlots.Count; start++)
            {
                if (_slotParity.ContainsKey(start)) continue;
                _slotParity[start] = 0;
                q.Enqueue(start);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    int nextP = 1 - _slotParity[cur];
                    var s = CurrentPuzzle.BoardSlots[cur];
                    int[] nb = { s.Left, s.Right, s.Up, s.Down };
                    foreach (int n in nb)
                    {
                        if (n >= 0 && n < CurrentPuzzle.BoardSlots.Count && !_slotParity.ContainsKey(n))
                        {
                            _slotParity[n] = nextP;
                            q.Enqueue(n);
                        }
                    }
                }
            }

            foreach (var t in _allTiles)
            {
                if (t.HasGear && !t.IsEngine && _slotParity.TryGetValue(t.CurrentSlot, out int p))
                    t.GearPhaseRad = p == 1 ? Mathf.PI / Mathf.Max(1, Mathf.Abs(t.GearTeeth)) : 0f;
            }
        }

        private static bool HasMovableSlot(PuzzleData puzzle, int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= puzzle.BoardSlots.Count)
                return false;
            return puzzle.BoardSlots[slotIndex].SlideMask != "0000";
        }

        private void BuildTileVisuals(TileInstance instance, TileData tileData)
        {
            var assets = CogsAssetLibrary.Instance;
            bool isCubePuzzle = CurrentPuzzle != null && (
                CurrentPuzzle.Models.Exists(m => !string.IsNullOrEmpty(m.MeshPath) && m.MeshPath.ToLowerInvariant().Contains("cube")) ||
                CurrentPuzzle.Tiles.Exists(t => t.Gadgets.Exists(g => !string.IsNullOrEmpty(g.LibMesh) && g.LibMesh.ToLowerInvariant().Contains("cube"))));
            bool hasTileBase = tileData.Gadgets.Exists(g =>
                g.Type == "geometry" &&
                ((g.LibMesh ?? string.Empty).ToLowerInvariant().Contains("tile") ||
                 (g.LibMesh ?? string.Empty).ToLowerInvariant().Contains("block")));
            int hammerNodeCursor = 0;

            foreach (var gadget in tileData.Gadgets)
            {
                // MESHID -1 (or no mesh reference) denotes an invisible logic-only gadget (e.g. multi-slot edge pipes)
                if (gadget.MeshId == "-1" || (string.IsNullOrEmpty(gadget.MeshId) && string.IsNullOrEmpty(gadget.LibMesh)))
                    continue;

                var partGo = new GameObject($"Gadget_{gadget.Type}");
                partGo.transform.SetParent(instance.transform, false);

                Vector3 pos = gadget.Translate * tileScale;
                if (isCubePuzzle && !instance.IsMovable && instance.CurrentSlot >= 0 && gadget.Type == "gear" && !hasTileBase)
                    pos.y += 0.06f * tileScale;
                Quaternion rot = Quaternion.identity;
                bool isPegGearPureYRot = gadget.Type == "gear" && instance.HasAnyPegs &&
                    gadget.Rotations.TrueForAll(r => Mathf.Abs(r.x) < 0.01f && Mathf.Abs(r.z) < 0.01f);
                foreach (var r in gadget.Rotations)
                {
                    if (r.sqrMagnitude > 0.0001f)
                    {
                        Vector3 axis = new Vector3(r.x, r.y, r.z).normalized;
                        float deg = (isPegGearPureYRot ? -r.w : r.w) * Mathf.Rad2Deg;
                        // Cogs applies sequential ROTATE commands in tile space (v * R1 * R2 * ...),
                        // which corresponds to pre-multiplication (Rn * ... * R2 * R1 * v) in Unity.
                        rot = Quaternion.AngleAxis(deg, axis) * rot;
                    }
                }

                var mf = partGo.AddComponent<MeshFilter>();
                var mr = partGo.AddComponent<MeshRenderer>();
                if (assets != null)
                {
                    mf.sharedMesh = assets.ResolveMesh(CurrentPuzzle, gadget);
                    var prefabMat = assets.ResolvePrefabMaterial(CurrentPuzzle, gadget);
                    mr.sharedMaterial = prefabMat != null
                        ? prefabMat
                        : assets.ResolveMaterial(CurrentPuzzle, gadget.MaterialId, gadget.LibMaterial);
                }

                string meshName = mf.sharedMesh != null ? mf.sharedMesh.name : string.Empty;
                string meshLower = meshName.ToLowerInvariant();

                Vector3 finalScale = gadget.Scale * tileScale;
                if (assets != null)
                {
                    bool isWoodBase = meshLower == "tile" || meshLower == "tilepod" || meshLower == "block";
                    bool isStandardGear = gadget.Type == "gear" && !meshLower.Contains("split") && !meshLower.Contains("crank");
                    if (!isWoodBase && !isStandardGear)
                    {
                        Vector3 prefabMeshScale = assets.ResolvePrefabMeshScale(CurrentPuzzle, gadget, mf.sharedMesh);
                        finalScale = Vector3.Scale(finalScale, prefabMeshScale);
                    }
                }

                partGo.transform.localPosition = pos;
                partGo.transform.localRotation = rot;
                partGo.transform.localScale = finalScale;

                if (gadget.Type == "gear")
                    instance.RegisterSpinningPart(partGo.transform, mf.sharedMesh);

                if (gadget.Type == "hammer" || meshName.ToLowerInvariant().Contains("hammer"))
                {
                    instance.RegisterHammerPart(partGo.transform, meshName);
                    if (gadget.Type == "hammer" && hammerNodeCursor < instance.Hammers.Count)
                        instance.Hammers[hammerNodeCursor++].VisualTransform = partGo.transform;
                }

                if (instance.CurrentSlot < 0 && mf != null && mf.sharedMesh != null)
                {
                    var mc = partGo.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                }

                if (meshName.ToLowerInvariant().Contains("blades"))
                {
                    _hasPropeller = true;
                    instance.RegisterSpinningPart(partGo.transform);
                }

                if (gadget.Type == "balloon" || meshName.ToLowerInvariant().Contains("balloon"))
                {
                    _hasBalloon = true;
                    instance.RegisterBalloonPart(partGo.transform);
                }
                if (meshName.ToLowerInvariant().Contains("spinner"))
                    _hasSpinner = true;
                if (meshLower.Contains("rocket"))
                    _hasRocket = true;
                if ((gadget.Type.Equals("scroller", StringComparison.OrdinalIgnoreCase) || meshLower == "scroller") && assets != null)
                {
                    var scrollMat = assets.CreateCreditsScrollerMaterial(gadget.GetString("LIBSTRING", "strCredits"), mr.sharedMaterial);
                    if (scrollMat != null)
                    {
                        mr.sharedMaterial = scrollMat;
                        _scrollerMaterials.Add(scrollMat);
                    }
                }
                if (meshLower.Contains("splitgear"))
                {
                    int splitTeeth = meshLower.Contains("12") ? 12 : 20;
                    _splitGearParts.Add((partGo.transform, rot, splitTeeth));
                }
                if (gadget.Type == "chime")
                    _hasAnyChime = true;
                if (meshName.Equals("jack", StringComparison.OrdinalIgnoreCase))
                {
                    _jackTransform = partGo.transform;
                    _jackBaseLocalPos = pos;
                }
                if (meshName.Equals("boxTop", StringComparison.OrdinalIgnoreCase) && pos.y > 0.01f)
                {
                    _boxTopTransform = partGo.transform;
                    _boxTopBaseLocalRot = rot;
                }
            }
        }

        /// <summary>
        /// Attempts to slide the clicked/pushed tile toward an empty slot along any valid slide direction,
        /// supporting multi-tile line pushes just like Cogs.
        /// </summary>
        private void ComputeHammer3DContactAngles()
        {
            if (CurrentPuzzle == null) return;

            foreach (var ht in _allTiles)
            {
                if (!ht.HasHammer) continue;
                foreach (var hn in ht.Hammers)
                {
                    if (hn.VisualTransform == null || hn.PowerSourceSlot < 0 || hn.PowerSourceSlot >= CurrentPuzzle.BoardSlots.Count)
                        continue;

                    // Raw lever-tail tip in hammerLeft / hammerRight mesh assets is at (+0.53, 0.20, 0)
                    Vector3 tailWorld = hn.VisualTransform.TransformPoint(new Vector3(0.53f, 0.20f, 0f));

                    // Find a gear on the connected board component of PowerSourceSlot to determine its 3D gear plane & offset
                    TileInstance sampleGear = null;
                    var bfsQ = new Queue<int>();
                    var seen = new HashSet<int> { hn.PowerSourceSlot };
                    bfsQ.Enqueue(hn.PowerSourceSlot);
                    while (bfsQ.Count > 0)
                    {
                        int cs = bfsQ.Dequeue();
                        if (_slotOccupants.TryGetValue(cs, out var occ) && occ != null && occ.HasGear)
                        {
                            sampleGear = occ;
                            break;
                        }
                        var bs = CurrentPuzzle.BoardSlots[cs];
                        int[] nb = { bs.Left, bs.Right, bs.Up, bs.Down };
                        foreach (int n in nb)
                        {
                            if (n >= 0 && n < CurrentPuzzle.BoardSlots.Count && seen.Add(n))
                                bfsQ.Enqueue(n);
                        }
                    }
                    if (sampleGear == null)
                        sampleGear = _allTiles.Find(t => t.HasGear);

                    var pSlot = CurrentPuzzle.BoardSlots[hn.PowerSourceSlot];
                    Quaternion gPlane = sampleGear != null ? sampleGear.GearPlaneRotation : Quaternion.identity;
                    Vector3 gOffset = sampleGear != null ? sampleGear.GearLocalOffset : new Vector3(0f, 0.35f, 0f);
                    Vector3 gearCenterLocalOnBoard = (pSlot.Position + (pSlot.Rotation * gOffset)) * tileScale;
                    Vector3 gearCenterWorld = transform.TransformPoint(gearCenterLocalOnBoard);
                    Quaternion gearPlaneWorldRot = transform.rotation * pSlot.Rotation * gPlane;

                    Vector3 relInPlane = Quaternion.Inverse(gearPlaneWorldRot) * (tailWorld - gearCenterWorld);
                    hn.PowerAngle = Mathf.Repeat(Mathf.Atan2(relInPlane.z, relInPlane.x), Mathf.PI * 2f);
                }
            }
        }

        private class TuneRequirement
        {
            public int ChimeTile;
            public float WindowMs = 3000f;
            public float ErrorMs = 100f;
            public int Count;
            public float FirstOffsetMs;
            public float[] DeltasMs = Array.Empty<float>();
            public bool IsDynamicChime;
            public int TargetDynamicSlot = -1;
            public int PowerSourceSlot = -1;
            public float PowerAngle = Mathf.PI * 0.5f;
        }

        public void StopAutoSolver()
        {
            _searchRunning = false;   // a cancelled search may still finish in the background, but nothing uses it
            if (_solveCts != null)
            {
                _solveCts.Cancel();
                _solveCts.Dispose();
                _solveCts = null;
            }
            if (_solveCoroutine != null)
            {
                StopCoroutine(_solveCoroutine);
                _solveCoroutine = null;
                OnAutoSolveStateChanged?.Invoke(false);
            }
        }

        public void SolvePuzzleForTesting()
        {
            if (CurrentPuzzle == null || IsSolved) return;

            StopAutoSolver();
            _solveCts = new CancellationTokenSource();
            _solveCoroutine = StartCoroutine(SolveAsyncAndPlayRoutine(_solveCts.Token));
            OnAutoSolveStateChanged?.Invoke(true);
        }

        /// <summary>
        /// Everything the solver reads about the current board, copied on the main thread so the background search
        /// never sees the live collections change under it (a player slide, or ClearBoard on a level change).
        /// The tiles' own configuration (gear/pipe layers, pegs, names) is fixed once a puzzle is built.
        /// </summary>
        private sealed class SolverSnapshot
        {
            public PuzzleData Puzzle;
            public List<TileInstance> AllTiles;
            public Dictionary<int, TileInstance> SlotOccupants;
            public int[] TileSlots;                 // CurrentSlot of AllTiles[i] at the moment of the copy
            public List<TuneRequirement> TuneReqs;
            public ScrambleKind ScrambleMode;
        }

        private SolverSnapshot TakeSolverSnapshot()
        {
            var tiles = new List<TileInstance>(_allTiles);
            var slots = new int[tiles.Count];
            for (int i = 0; i < tiles.Count; i++)
                slots[i] = tiles[i] != null ? tiles[i].CurrentSlot : -1;
            return new SolverSnapshot
            {
                Puzzle = CurrentPuzzle,
                AllTiles = tiles,
                SlotOccupants = new Dictionary<int, TileInstance>(_slotOccupants),
                TileSlots = slots,
                TuneReqs = BuildTuneRequirements(),
                ScrambleMode = ScrambleChoice,
            };
        }

        // ---------------------------------------------------------------- generated puzzles

        /// <summary>True while GenerateScramble is searching (player slides wait, like during a solve).</summary>
        public bool IsGeneratingScramble { get; private set; }

        /// <summary>
        /// Makes a new puzzle from the built one (the template, built with its own scramble for the
        /// current ScrambleChoice): solves that scramble for the target length and the solved
        /// layout; then, when <paramref name="choosePieces"/>, swaps a few pieces for others from
        /// the same puzzle (see ChoosePieces) so it solves differently, and has the solver find
        /// the new solved layout; then walks away from the solved layout with random legal pushes,
        /// measuring each candidate with the solver, until one lands within ~15% of the target
        /// (and, for the Moves challenge, within its move limit). Without choosePieces it uses
        /// <paramref name="pieces"/> as given (null: the puzzle's own). The board itself isn't
        /// changed. <paramref name="done"/> gets the pieces used (or null) and the layout (one
        /// slot per puzzle tile, like a SCRAMBLE line), or null for the layout if nothing worked;
        /// <paramref name="progress"/> gets 0..1 now and then.
        /// </summary>
        public System.Collections.IEnumerator GenerateScramble(int seed, int[] pieces, bool choosePieces,
            Action<int[], int[]> done, Action<float> progress = null)
        {
            if (CurrentPuzzle == null) { done?.Invoke(pieces, null); yield break; }
            StopAutoSolver();
            var snapshot = TakeSolverSnapshot();
            var kind = ScrambleChoice;
            var cts = new CancellationTokenSource();
            _generateCts = cts;
            IsGeneratingScramble = true;
            _searchRunning = true;
            float shared = 0f;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int[] usedPieces = pieces, slots = null;
            var probes = new List<GameObject>();
            try
            {
                // 1. The template's own scramble, solved.
                var baseTask = Task.Run(() => GenerateBaseline(snapshot, kind, cts.Token), cts.Token);
                while (!baseTask.IsCompleted)
                {
                    progress?.Invoke(0.05f);
                    yield return null;
                }
                if (baseTask.IsFaulted)
                    Debug.LogError($"[CogVR] Puzzle generation failed for '{snapshot.Puzzle?.Name}': {baseTask.Exception?.GetBaseException()}");
                var baseline = baseTask.Status == TaskStatus.RanToCompletion ? baseTask.Result : null;

                if (baseline != null && !cts.IsCancellationRequested)
                {
                    // 2. Pieces to try: a few random swaps, then the puzzle's own as a last resort.
                    var rng = new System.Random(seed);
                    var candidates = new List<int[]>();
                    if (choosePieces)
                    {
                        for (int c = 0; c < PieceTries; c++)
                        {
                            var p = ChoosePieces(snapshot, rng);
                            if (p != null) candidates.Add(p);
                        }
                        candidates.Add(null);
                    }
                    else candidates.Add(pieces);

                    // 3. For each, the new solved layout and a scramble from it.
                    for (int c = 0; c < candidates.Count && slots == null && !cts.IsCancellationRequested; c++)
                    {
                        bool last = c == candidates.Count - 1;
                        if (!last && clock.ElapsedMilliseconds > PieceBudgetMs) { c = candidates.Count - 2; continue; }
                        var cand = candidates[c];
                        var tiles = cand != null ? MakeProbeTiles(snapshot, cand, probes) : snapshot.AllTiles;
                        bool requireChange = choosePieces && !last;
                        int candSeed = seed + c * 7717;
                        int index = c;
                        shared = 0f;
                        var task = Task.Run(() => GenerateWithPieces(snapshot, tiles, baseline, kind, candSeed, requireChange,
                                                                     cts.Token, pr => shared = pr), cts.Token);
                        while (!task.IsCompleted)
                        {
                            progress?.Invoke(Mathf.Clamp01(0.1f + 0.9f * (index + shared) / candidates.Count));
                            yield return null;
                        }
                        if (task.IsFaulted)
                            Debug.LogError($"[CogVR] Puzzle generation failed for '{snapshot.Puzzle?.Name}': {task.Exception?.GetBaseException()}");
                        else if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
                        {
                            slots = task.Result;
                            usedPieces = cand;
                        }
                    }
                }
            }
            finally
            {
                _searchRunning = false;
                IsGeneratingScramble = false;
                if (_generateCts == cts) _generateCts = null;
                foreach (var go in probes) if (go != null) Destroy(go);
                cts.Dispose();
            }
            progress?.Invoke(1f);
            done?.Invoke(usedPieces, slots);
        }

        private const int PieceTries = 4;           // sets of piece swaps tried before keeping the originals
        private const long PieceBudgetMs = 25000;   // then go straight to the originals
        private const int PieceSolveMs = 8000;      // one solve with swapped pieces: longer means give up on them
        private const int WalkSolveMs = 10000;      // one candidate scramble: longer means try another

        private CancellationTokenSource _generateCts;

        /// <summary>Stops a running GenerateScramble (its callback then gets no layout).</summary>
        public void CancelGenerateScramble()
        {
            try { _generateCts?.Cancel(); } catch (ObjectDisposedException) { }
        }

        private sealed class GenerateBaselineResult
        {
            public int Target;       // the template scramble's solution length (capped for Moves)
            public int[] Start;      // the template scramble
            public int[] Solved;     // where its solution ends
        }

        private List<(TileInstance tile, SlideDirection dir)> SolveLayout(SolverSnapshot snap, List<TileInstance> tiles, int[] layout,
                                                                         ScrambleKind kind, CancellationToken ct)
        {
            int slotCount = snap.Puzzle.BoardSlots.Count;
            var s2 = new SolverSnapshot
            {
                Puzzle = snap.Puzzle,
                AllTiles = tiles,
                SlotOccupants = new Dictionary<int, TileInstance>(),
                TileSlots = (int[])layout.Clone(),
                TuneReqs = CloneTuneRequirements(snap.TuneReqs),
                ScrambleMode = kind,
            };
            for (int i = 0; i < layout.Length; i++)
                if (layout[i] >= 0 && layout[i] < slotCount && tiles[i] != null) s2.SlotOccupants[layout[i]] = tiles[i];
            return FindSlideSolution(s2, ct);
        }

        /// <summary>
        /// SolveLayout with a time limit: null if it runs out (or <paramref name="ct"/> is cancelled).
        /// The solver can search for a long time when there is no solution, e.g. with swapped pieces.
        /// </summary>
        private List<(TileInstance tile, SlideDirection dir)> SolveLayoutTimed(SolverSnapshot snap, List<TileInstance> tiles, int[] layout,
                                                                              ScrambleKind kind, CancellationToken ct, int ms, out bool timedOut)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(ms);
                var result = SolveLayout(snap, tiles, layout, kind, limit.Token);
                timedOut = limit.IsCancellationRequested && !ct.IsCancellationRequested;
                return timedOut ? null : result;
            }
        }

        /// <summary>Plays a solution on a copy of <paramref name="from"/>; null if it can't be replayed.</summary>
        private static int[] ReplaySolution(PuzzleData puzzle, List<TileInstance> tiles, int[] from,
                                            List<(TileInstance tile, SlideDirection dir)> solution)
        {
            var index = new Dictionary<TileInstance, int>();
            for (int i = 0; i < tiles.Count; i++) if (tiles[i] != null) index[tiles[i]] = i;
            var layout = (int[])from.Clone();
            var occ = Occupancy(layout, puzzle.BoardSlots.Count);
            foreach (var (tile, dir) in solution)
                if (tile == null || !index.TryGetValue(tile, out int ti) || !PushInLayout(puzzle, tiles, layout, occ, ti, dir))
                    return null;
            return layout;
        }

        private GenerateBaselineResult GenerateBaseline(SolverSnapshot snap, ScrambleKind kind, CancellationToken ct)
        {
            var puzzle = snap.Puzzle;
            var start = (int[])snap.TileSlots.Clone();
            var solution = SolveLayout(snap, snap.AllTiles, start, kind, ct);
            if (solution == null || solution.Count == 0 || ct.IsCancellationRequested) return null;
            var solved = ReplaySolution(puzzle, snap.AllTiles, start, solution);
            if (solved == null)
            {
                Debug.LogWarning($"[CogVR] Generate: couldn't replay the solution of '{puzzle.Name}'.");
                return null;
            }
            var check = SolveLayout(snap, snap.AllTiles, solved, kind, ct);
            if (check == null || check.Count != 0)
            {
                Debug.LogWarning($"[CogVR] Generate: the replayed solution of '{puzzle.Name}' doesn't solve it.");
                return null;
            }
            int limit = kind == ScrambleKind.Moves ? MovesChallengeLimit : int.MaxValue;
            return new GenerateBaselineResult { Target = Math.Min(solution.Count, limit), Start = start, Solved = solved };
        }

        /// <summary>
        /// With <paramref name="tiles"/> (the board's, some maybe swapped for probes with other
        /// pieces): the solved layout for them, then a scramble from it. Null if these pieces
        /// can't be solved (or, with <paramref name="requireChange"/>, still solve exactly as the
        /// original did), or no scramble near the target turned up.
        /// </summary>
        private int[] GenerateWithPieces(SolverSnapshot snap, List<TileInstance> tiles, GenerateBaselineResult baseline,
                                         ScrambleKind kind, int seed, bool requireChange, CancellationToken ct, Action<float> progress)
        {
            var puzzle = snap.Puzzle;
            int[] solved = baseline.Solved;
            if (!ReferenceEquals(tiles, snap.AllTiles))
            {
                var solution = SolveLayoutTimed(snap, tiles, solved, kind, ct, PieceSolveMs, out bool timedOut);
                if (solution == null || ct.IsCancellationRequested)
                {
                    Debug.Log(timedOut
                        ? $"[CogVR] Generate: '{puzzle.Name}' with these pieces took too long to solve; giving up on them."
                        : $"[CogVR] Generate: '{puzzle.Name}' with these pieces didn't solve; trying others.");
                    return null;
                }
                if (solution.Count == 0 && requireChange)
                {
                    Debug.Log($"[CogVR] Generate: '{puzzle.Name}' still solves the same way with these pieces; trying others.");
                    return null;
                }
                var moved = ReplaySolution(puzzle, tiles, solved, solution);
                var check = moved != null ? SolveLayoutTimed(snap, tiles, moved, kind, ct, PieceSolveMs, out _) : null;
                if (check == null || check.Count != 0) return null;
                Debug.Log($"[CogVR] Generate: '{puzzle.Name}' with swapped pieces solves {solution.Count} moves from the original's solution.");
                solved = moved;
            }
            progress?.Invoke(0.15f);
            return WalkScramble(snap, tiles, solved, baseline, kind, seed, ct, p => progress?.Invoke(0.15f + 0.85f * p));
        }

        private int[] WalkScramble(SolverSnapshot snap, List<TileInstance> tiles, int[] solved, GenerateBaselineResult baseline,
                                   ScrambleKind kind, int seed, CancellationToken ct, Action<float> progress)
        {
            var puzzle = snap.Puzzle;
            int target = baseline.Target;
            int limit = kind == ScrambleKind.Moves ? MovesChallengeLimit : int.MaxValue;
            var rng = new System.Random(seed);
            int tolerance = Math.Max(1, (int)Math.Round(target * 0.15f));
            int steps = Math.Max(3, target * 2);
            int[] best = null;
            int bestError = int.MaxValue, bestLength = -1;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            const int MaxAttempts = 24;
            const long MaxMs = 25000;
            for (int attempt = 0; attempt < MaxAttempts && clock.ElapsedMilliseconds < MaxMs; attempt++)
            {
                if (ct.IsCancellationRequested) return null;
                progress?.Invoke(Math.Max(attempt / (float)MaxAttempts, clock.ElapsedMilliseconds / (float)MaxMs));
                var candidate = RandomWalkLayout(puzzle, tiles, solved, steps, rng);
                if (candidate == null || SameLayout(candidate, baseline.Start) || SameLayout(candidate, solved)) { steps++; continue; }
                var solution = SolveLayoutTimed(snap, tiles, candidate, kind, ct, WalkSolveMs, out _);
                if (solution == null) continue;            // the solver gave up (or ran out of time): try another
                int length = solution.Count;
                if (length == 0) { steps += 2; continue; }  // walked back into a solved layout
                if (length > limit) { steps = Math.Max(1, steps * 2 / 3); continue; }
                int error = Math.Abs(length - target);
                if (error < bestError) { bestError = error; best = candidate; bestLength = length; }
                if (error <= tolerance) break;
                steps = length < target ? steps + Math.Max(1, (target - length) * 2) : Math.Max(1, steps - Math.Max(1, length - target));
            }
            if (best != null)
                Debug.Log($"[CogVR] Generated a {kind} scramble for '{puzzle.Name}': solver {bestLength} moves (template {target}), {clock.ElapsedMilliseconds} ms.");
            return best;
        }

        // ---- piece swaps for generated puzzles

        /// <summary>
        /// Picks 2-4 tiles to take another tile's piece from the same puzzle: a pipe for another
        /// shape of pipe (same colours), a gear for another gear, or a gear or pipe for a blank
        /// and back (fewer or more of them). Locked tiles only swap with locked tiles, movable with
        /// movable. Tiles the puzzle depends on keep their pieces: finish-condition targets and
        /// named tiles, engines and steam sources, chimes and hammers, balloons, gears with 3D pegs,
        /// and anything another tile refers to. Returns one entry per tile (-1 or the donor), or
        /// null if nothing can swap.
        /// </summary>
        private static int[] ChoosePieces(SolverSnapshot snap, System.Random rng)
        {
            var puzzle = snap.Puzzle;
            var tiles = snap.AllTiles;
            int n = tiles.Count;
            if (puzzle.Tiles.Count != n) return null;

            var kept = new HashSet<int>();
            var keptNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var fc in puzzle.FinishConditions)
            {
                if (fc.Tile >= 0) kept.Add(fc.Tile);
                if (fc.Extra != null && fc.Extra.TryGetValue("name", out string nm) && !string.IsNullOrEmpty(nm)) keptNames.Add(nm);
            }
            if (snap.TuneReqs != null)
                foreach (var r in snap.TuneReqs) if (r != null && r.ChimeTile >= 0) kept.Add(r.ChimeTile);
            foreach (var t in tiles)
            {
                if (t == null) continue;
                if (t.SteamPowerTile >= 0) kept.Add(t.SteamPowerTile);
                if (t.BalloonSteamPowerTile >= 0) kept.Add(t.BalloonSteamPowerTile);
                if (t.HammerChimeTile >= 0) kept.Add(t.HammerChimeTile);
            }

            string Category(int i)
            {
                var t = tiles[i];
                if (t == null || snap.TileSlots[i] < 0 || kept.Contains(i)) return null;
                if (t.Data == null || keptNames.Contains(t.Data.Name ?? string.Empty)) return null;
                if (t.HasChime || t.HasHammer || t.HasBalloon || t.IsEngine || t.IsSteamSource || t.IsEmitFire || t.HasAnyPegs) return null;
                if (t.HasGear && t.HasPipe) return null;
                int colour = 0;
                foreach (var g in t.Data.Gadgets)
                {
                    if (g?.Params == null) continue;
                    foreach (var key in new[] { "STEAMPOWER", "CHIMETILE", "POWERSOURCE", "DYNAMICCHIME", "SOURCE", "ENGINESPEED" })
                        if (g.Params.ContainsKey(key)) return null;
                    if (g.Params.ContainsKey("COLOR")) colour = g.GetInt("COLOR", 0);
                }
                if (t.HasGear) return "gear";
                if (t.HasPipe) return $"pipe:{colour}:{t.RequiredColor}";
                return "blank";
            }

            string Signature(int i)
            {
                var sb = new StringBuilder();
                foreach (var g in puzzle.Tiles[i].Gadgets)
                {
                    if (g == null) continue;
                    sb.Append(g.Type).Append('/').Append(g.Layer).Append('/').Append(g.MeshId).Append('/').Append(g.LibMesh).Append('/')
                      .Append(g.MaterialId).Append('/').Append(g.LibMaterial).Append('/').Append(g.Translate).Append('/').Append(g.Scale);
                    foreach (var r in g.Rotations) sb.Append(r);
                    if (g.Params != null)
                        foreach (var kv in g.Params.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                            sb.Append(kv.Key).Append('=').Append(kv.Value).Append(';');
                    sb.Append('|');
                }
                return sb.ToString();
            }

            var cats = new string[n];
            var sigs = new string[n];
            var eligible = new List<int>();
            for (int i = 0; i < n; i++)
            {
                cats[i] = Category(i);
                if (cats[i] == null) continue;
                sigs[i] = Signature(i);
                eligible.Add(i);
            }

            bool Compatible(int r, int d)
            {
                if (r == d || tiles[r].IsMovable != tiles[d].IsMovable || sigs[r] == sigs[d]) return false;
                string a = cats[r], b = cats[d];
                if (a == b) return true;
                return a == "blank" || b == "blank";    // add or remove a gear or a pipe
            }

            int want = rng.Next(2, 5);
            var pieces = new int[n];
            for (int i = 0; i < n; i++) pieces[i] = -1;
            int count = 0;
            var donors = new List<int>();
            for (int attempt = 0; attempt < 60 && count < want && eligible.Count > 0; attempt++)
            {
                int r = eligible[rng.Next(eligible.Count)];
                if (pieces[r] >= 0) continue;
                donors.Clear();
                foreach (int d in eligible) if (Compatible(r, d)) donors.Add(d);
                if (donors.Count == 0) continue;
                pieces[r] = donors[rng.Next(donors.Count)];
                count++;
            }
            return count > 0 ? pieces : null;
        }

        /// <summary>
        /// The board's tiles with the swapped ones replaced by hidden, inactive stand-ins built from
        /// their new pieces, for the solver (it reads only what Initialize works out).
        /// </summary>
        private static List<TileInstance> MakeProbeTiles(SolverSnapshot snap, int[] pieces, List<GameObject> holders)
        {
            var tiles = new List<TileInstance>(snap.AllTiles);
            for (int i = 0; i < pieces.Length && i < tiles.Count; i++)
            {
                int d = pieces[i];
                if (d < 0 || d == i || d >= snap.Puzzle.Tiles.Count || tiles[i] == null) continue;
                var src = snap.Puzzle.Tiles[d];
                var data = new TileData
                {
                    Name = src.Name,
                    Position = snap.Puzzle.Tiles[i].Position,
                    Gadgets = CogsGeneratedPuzzles.CloneGadgets(src.Gadgets),
                };
                var go = new GameObject("CogVR_GeneratePieceProbe");
                go.SetActive(false);
                go.hideFlags = HideFlags.HideAndDontSave;
                holders.Add(go);
                var probe = go.AddComponent<TileInstance>();
                probe.Initialize(data, snap.TileSlots[i], tiles[i].IsMovable);
                tiles[i] = probe;
            }
            return tiles;
        }

        private static List<TuneRequirement> CloneTuneRequirements(List<TuneRequirement> src)
        {
            if (src == null) return null;
            var list = new List<TuneRequirement>(src.Count);
            foreach (var r in src)
            {
                if (r == null) { list.Add(null); continue; }
                list.Add(new TuneRequirement
                {
                    ChimeTile = r.ChimeTile, WindowMs = r.WindowMs, ErrorMs = r.ErrorMs, Count = r.Count,
                    FirstOffsetMs = r.FirstOffsetMs, DeltasMs = r.DeltasMs != null ? (float[])r.DeltasMs.Clone() : Array.Empty<float>(),
                    IsDynamicChime = r.IsDynamicChime, TargetDynamicSlot = r.TargetDynamicSlot,
                    PowerSourceSlot = r.PowerSourceSlot, PowerAngle = r.PowerAngle,
                });
            }
            return list;
        }

        private static int[] Occupancy(int[] layout, int slotCount)
        {
            var occ = new int[slotCount];
            for (int s = 0; s < slotCount; s++) occ[s] = -1;
            for (int i = 0; i < layout.Length; i++)
                if (layout[i] >= 0 && layout[i] < slotCount) occ[layout[i]] = i;
            return occ;
        }

        private static bool SameLayout(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// TryPushLine on a layout instead of the live board: tile <paramref name="ti"/> pushes the
        /// line in front of it one slot along <paramref name="dir"/> into the first empty slot.
        /// </summary>
        private static bool PushInLayout(PuzzleData puzzle, List<TileInstance> tiles, int[] layout, int[] occ, int ti, SlideDirection dir, bool apply = true)
        {
            int startSlot = layout[ti];
            int slotCount = puzzle.BoardSlots.Count;
            if (startSlot < 0 || startSlot >= slotCount || tiles[ti] == null || !tiles[ti].IsMovable) return false;
            var chain = new List<int>();
            int cursor = startSlot;
            while (cursor >= 0 && cursor < slotCount)
            {
                var slot = puzzle.BoardSlots[cursor];
                if (!CanSlideInDirection(slot, dir)) return false;
                int next = GetNeighbor(slot, dir);
                if (next < 0 || next >= slotCount) return false;
                if (next == startSlot || chain.Count >= slotCount) return false;
                chain.Add(cursor);
                if (occ[next] < 0)
                {
                    if (!apply) return true;
                    for (int i = chain.Count - 1; i >= 0; i--)
                    {
                        int from = chain[i];
                        int to = i == chain.Count - 1 ? next : chain[i + 1];
                        int t = occ[from];
                        occ[to] = t;
                        occ[from] = -1;
                        layout[t] = to;
                    }
                    return true;
                }
                int ahead = occ[next];
                if (tiles[ahead] == null || !tiles[ahead].IsMovable) return false;
                if (chain.Contains(next)) return false;
                cursor = next;
            }
            return false;
        }

        private static readonly SlideDirection[] AllSlideDirections =
            { SlideDirection.Left, SlideDirection.Right, SlideDirection.Up, SlideDirection.Down };

        /// <summary><paramref name="steps"/> random legal pushes from <paramref name="from"/>, never straight back.</summary>
        private static int[] RandomWalkLayout(PuzzleData puzzle, List<TileInstance> tiles, int[] from, int steps, System.Random rng)
        {
            var layout = (int[])from.Clone();
            var occ = Occupancy(layout, puzzle.BoardSlots.Count);
            var options = new List<(int tile, SlideDirection dir)>();
            int lastTile = -1;
            SlideDirection lastDir = SlideDirection.Left;
            for (int step = 0; step < steps; step++)
            {
                options.Clear();
                for (int i = 0; i < tiles.Count; i++)
                {
                    if (tiles[i] == null || !tiles[i].IsMovable || layout[i] < 0) continue;
                    foreach (var d in AllSlideDirections)
                    {
                        if (i == lastTile && d == Opposite(lastDir)) continue;
                        if (PushInLayout(puzzle, tiles, layout, occ, i, d, apply: false)) options.Add((i, d));
                    }
                }
                if (options.Count == 0) break;
                var (ti, dir) = options[rng.Next(options.Count)];
                // The tile that ends up nearest the old gap leads the way back; remember the pushed one.
                PushInLayout(puzzle, tiles, layout, occ, ti, dir);
                lastTile = ti;
                lastDir = dir;
            }
            return layout;
        }

        private static SlideDirection Opposite(SlideDirection d)
        {
            return d switch
            {
                SlideDirection.Left => SlideDirection.Right,
                SlideDirection.Right => SlideDirection.Left,
                SlideDirection.Up => SlideDirection.Down,
                _ => SlideDirection.Up,
            };
        }

        private System.Collections.IEnumerator SolveAsyncAndPlayRoutine(CancellationToken ct)
        {
            // Copy the board here on the main thread; tile slides are refused while the search runs (TrySlideTile).
            var snapshot = TakeSolverSnapshot();
            _searchRunning = true;
            var searchTask = Task.Run(() => FindSlideSolution(snapshot, ct), ct);
            while (!searchTask.IsCompleted)
            {
                if (ct.IsCancellationRequested)
                {
                    _searchRunning = false;
                    yield break;
                }
                yield return null;
            }
            _searchRunning = false;

            if (searchTask.IsFaulted)
                Debug.LogError($"[CogVR] Solver failed for '{CurrentPuzzle?.Name}': {searchTask.Exception?.GetBaseException()}");

            if (ct.IsCancellationRequested || searchTask.IsFaulted || searchTask.IsCanceled)
            {
                _solveCoroutine = null;
                OnAutoSolveStateChanged?.Invoke(false);
                yield break;
            }

            var moves = searchTask.Result;
            if (moves == null)
            {
                Debug.LogWarning($"[CogVR] Solver could not find a slide sequence for '{CurrentPuzzle?.Name}' within search limit.");
                _solveCoroutine = null;
                OnAutoSolveStateChanged?.Invoke(false);
                yield break;
            }

            WasSolverUsed = true;
            float stepDelay = moves.Count > 120 ? 0.07f : 0.14f;
            for (int i = 0; i < moves.Count;)
            {
                var (tile, dir) = moves[i];
                if (ct.IsCancellationRequested || IsSolved || tile == null) break;
                // The search plans single steps; a run of them that walks the gap straight back
                // along a line is one push of the farthest tile, as a player would make it.
                int run = LinePushRunLength(moves, i);
                if (run > 1 && TryPushLine(moves[i + run - 1].tile.CurrentSlot, dir))
                {
                    i += run;
                    yield return new WaitForSeconds(stepDelay * (1f + 0.35f * (run - 1)));
                    continue;
                }
                TrySlideTile(tile, dir);
                i++;
                yield return new WaitForSeconds(stepDelay);
            }

            if (!ct.IsCancellationRequested && !IsSolved && CurrentPuzzle != null)
            {
                AlignChimePhasesForTuneSolution();
            }
            _solveCoroutine = null;
            OnAutoSolveStateChanged?.Invoke(false);
        }

        /// <summary>
        /// How many of the planned single steps from <paramref name="start"/> make one straight push:
        /// each next step moves the tile directly behind the previous one, the same way, so
        /// pushing the last of them slides the whole line into the gap at once (same result).
        /// </summary>
        private int LinePushRunLength(List<(TileInstance tile, SlideDirection dir)> moves, int start)
        {
            if (CurrentPuzzle == null) return 1;
            var (first, dir) = moves[start];
            if (first == null) return 1;
            int slotCount = CurrentPuzzle.BoardSlots.Count;
            int gap = GetNeighbor(CurrentPuzzle.BoardSlots[first.CurrentSlot], dir);
            if (gap < 0 || _slotOccupants.ContainsKey(gap)) return 1;

            int run = 1;
            int ahead = first.CurrentSlot;
            for (int k = start + 1; k < moves.Count; k++)
            {
                var (t, d) = moves[k];
                if (t == null || d != dir || !t.IsMovable) break;
                int s = t.CurrentSlot;
                if (s < 0 || s >= slotCount) break;
                var slot = CurrentPuzzle.BoardSlots[s];
                if (!CanSlideInDirection(slot, dir) || GetNeighbor(slot, dir) != ahead) break;
                if (!_slotOccupants.TryGetValue(s, out var occ) || occ != t) break;
                ahead = s;
                run++;
            }
            return run;
        }

        public void StopTargetTuneSample()
        {
            if (_tuneSampleCoroutine != null)
            {
                StopCoroutine(_tuneSampleCoroutine);
                _tuneSampleCoroutine = null;
                OnTuneSampleStateChanged?.Invoke(false);
            }
        }

        public void PlayTargetTuneSample()
        {
            if (_tuneSampleCoroutine != null)
            {
                StopTargetTuneSample();
                return;
            }

            var notes = BuildTargetTuneNotes();
            if (notes.Count == 0) return;

            _tuneSampleCoroutine = StartCoroutine(PlayTargetTuneSampleRoutine(notes));
            OnTuneSampleStateChanged?.Invoke(true);
        }

        private List<(float timeSec, int soundId)> BuildTargetTuneNotes()
        {
            var notes = new List<(float timeSec, int soundId)>();
            if (CurrentPuzzle == null || _allTiles.Count == 0)
                return notes;

            var reqs = BuildTuneRequirements();
            int positiveReqCount = 0;
            foreach (var tr in reqs)
            {
                if (tr.Count <= 0 || tr.ChimeTile < 0 || tr.ChimeTile >= _allTiles.Count)
                    continue;
                positiveReqCount++;
                int soundId = _allTiles[tr.ChimeTile].ChimeSoundId;
                float tMs = tr.FirstOffsetMs;
                for (int k = 0; k < tr.Count; k++)
                {
                    if (k > 0) tMs += tr.DeltasMs[k - 1];
                    notes.Add((tMs * 0.001f, soundId));
                }
            }

            // On levels with < 2 tune blocks (e.g. One Chime or Silence), there is no multi-note melody button
            if (positiveReqCount < 2)
            {
                notes.Clear();
                return notes;
            }

            // Include any named chime tiles required at DYNAMICCHIME corner slots (e.g. Moving Targets high-C bells)
            var dynReqs = reqs.Where(r => r.IsDynamicChime && r.Count > 0).ToList();
            if (dynReqs.Count > 0)
            {
                var allHammers = new List<HammerNode>();
                foreach (var t in _allTiles) allHammers.AddRange(t.Hammers);

                float matchedTRefMs = 0f;
                foreach (var dr in dynReqs)
                {
                    if (dr.PowerSourceSlot >= 0 && _slotOccupants.TryGetValue(dr.PowerSourceSlot, out var eng) && eng != null && eng.HasGear)
                    {
                        float omega = eng.IsEngine ? eng.EngineSpeed : eng.CurrentAngularSpeed;
                        for (float tRef = -1000f; tRef < 3000f; tRef += 20f)
                        {
                            if (DoesGearPhaseMatchTune(eng, omega, 0f, dr.PowerAngle, tRef, dr))
                            {
                                matchedTRefMs = tRef;
                                break;
                            }
                        }
                        break;
                    }
                }

                foreach (var fc in CurrentPuzzle.FinishConditions)
                {
                    if (!fc.Type.Equals("tileName", StringComparison.OrdinalIgnoreCase)) continue;
                    int targetSlot = Mathf.RoundToInt(fc.TargetValue);
                    string expectedName = fc.Extra.TryGetValue("name", out string n) ? n : string.Empty;
                    var bellTile = _allTiles.Find(t => t.HasChime && string.Equals(t.Data?.Name, expectedName, StringComparison.OrdinalIgnoreCase));
                    var cornerHammer = allHammers.Find(h => h.DynamicChimeSlot == targetSlot);
                    if (bellTile == null || cornerHammer == null) continue;
                    if (!_slotOccupants.TryGetValue(cornerHammer.PowerSourceSlot, out var eng) || eng == null || !eng.HasGear) continue;

                    float omega = eng.IsEngine ? eng.EngineSpeed : eng.CurrentAngularSpeed;
                    if (Mathf.Abs(omega) < 0.01f) continue;
                    float periodMs = (Mathf.PI * 2f) / Mathf.Abs(omega) * 1000f;
                    for (int rep = -1; rep <= 2; rep++)
                    {
                        for (int p = 0; p < eng.PegPolarAnglesRad.Count; p++)
                        {
                            float curPolar = eng.PegPolarAnglesRad[p];
                            float travel = omega > 0f ? (curPolar - cornerHammer.PowerAngle) : (cornerHammer.PowerAngle - curPolar);
                            travel = Mathf.Repeat(travel, Mathf.PI * 2f);
                            float strikeMs = (travel / Mathf.Abs(omega) * 1000f) + rep * periodMs;
                            float songOffsetMs = strikeMs - matchedTRefMs;
                            if (songOffsetMs >= -25f && songOffsetMs <= 3550f)
                                notes.Add((Mathf.Max(0f, songOffsetMs) * 0.001f, bellTile.ChimeSoundId));
                        }
                    }
                }
            }

            notes.Sort((a, b) => a.timeSec.CompareTo(b.timeSec));
            if (notes.Count > 0)
            {
                float minT = notes[0].timeSec;
                for (int i = 0; i < notes.Count; i++)
                    notes[i] = (notes[i].timeSec - minT, notes[i].soundId);

                // If all notes strike simultaneously at t=0 (e.g. Simulchime), play a second beat so the rhythm is clear
                if (notes[notes.Count - 1].timeSec < 0.05f)
                {
                    int baseCount = notes.Count;
                    for (int i = 0; i < baseCount; i++)
                        notes.Add((1.92f, notes[i].soundId));
                }
            }
            return notes;
        }

        private System.Collections.IEnumerator PlayTargetTuneSampleRoutine(List<(float timeSec, int soundId)> notes)
        {
            float startTime = Time.unscaledTime + 0.05f;
            int idx = 0;
            while (idx < notes.Count)
            {
                float targetTime = startTime + notes[idx].timeSec;
                while (Time.unscaledTime < targetTime)
                    yield return null;

                AudioClip clip = ResolveChimeClip(notes[idx].soundId);
                if (clip != null && _uiAudioSource != null)
                    _uiAudioSource.PlayOneShot(clip, 0.95f * FxVolume);
                OnChimeStruck?.Invoke(notes[idx].soundId);
                idx++;
            }

            yield return new WaitForSecondsRealtime(0.45f);
            _tuneSampleCoroutine = null;
            OnTuneSampleStateChanged?.Invoke(false);
        }

        private void AlignChimePhasesForTuneSolution()
        {
            var tuneReqs = BuildTuneRequirements()
                .Where(r => !r.IsDynamicChime && r.Count > 0 && r.PowerSourceSlot >= 0)
                .ToList();
            if (tuneReqs.Count == 0) return;

            Dictionary<TileInstance, float> bestPhases = null;
            float bestMaxErrMs = float.MaxValue;

            // Search candidate song reference times on the actual tooth lattices of all active tune gears
            for (float tSongSec = 0.15f; tSongSec <= 4.20f; tSongSec += 0.005f)
            {
                var candidatePhases = new Dictionary<TileInstance, float>();
                float maxErrMs = 0f;
                bool allSnappedOk = true;

                foreach (var tr in tuneReqs)
                {
                    if (!_slotOccupants.TryGetValue(tr.PowerSourceSlot, out var gearTile) || gearTile == null ||
                        !gearTile.HasGear || !gearTile.HasAnyPegs || Mathf.Abs(gearTile.CurrentAngularSpeed) <= 0.01f)
                    {
                        allSnappedOk = false;
                        break;
                    }

                    float omega = gearTile.CurrentAngularSpeed;
                    float tFirstSec = tSongSec + tr.FirstOffsetMs * 0.001f;
                    float toothPitch = (Mathf.PI * 2f) / Mathf.Max(1, Mathf.Abs(gearTile.GearTeeth));
                    bool foundPeg = false;
                    float bestPegErr = float.MaxValue;
                    float bestSnapped = 0f;

                    for (int p = 0; p < gearTile.PegPolarAnglesRad.Count; p++)
                    {
                        float wantPhase = gearTile.PegPolarAnglesRad[p] - tr.PowerAngle - omega * tFirstSec;
                        float kTeeth = Mathf.Round((wantPhase - gearTile.GearPhaseRad) / toothPitch);
                        float snappedPhase = gearTile.GearPhaseRad + kTeeth * toothPitch;
                        float errMs = Mathf.Abs(snappedPhase - wantPhase) / Mathf.Abs(omega) * 1000f;
                        if (errMs < bestPegErr && DoesGearPhaseMatchTune(gearTile, omega, snappedPhase, tr.PowerAngle, tSongSec * 1000f, tr))
                        {
                            bestPegErr = errMs;
                            bestSnapped = snappedPhase;
                            foundPeg = true;
                        }
                    }

                    if (!foundPeg)
                    {
                        allSnappedOk = false;
                        break;
                    }

                    candidatePhases[gearTile] = bestSnapped;
                    if (bestPegErr > maxErrMs)
                        maxErrMs = bestPegErr;
                }

                if (allSnappedOk && maxErrMs < bestMaxErrMs)
                {
                    bestMaxErrMs = maxErrMs;
                    bestPhases = candidatePhases;
                    if (bestMaxErrMs < 2f)
                        break;
                }
            }

            // If integer tooth snapping still leaves > 20 ms skew (e.g. mixed-speed Simulchime II gear trains),
            // align to the exact target phase anchored on the first chime gear so simultaneous bells strike dead-on.
            if (bestPhases == null || bestMaxErrMs > 20f)
            {
                var tr0 = tuneReqs[0];
                if (_slotOccupants.TryGetValue(tr0.PowerSourceSlot, out var g0) && g0 != null &&
                    g0.HasGear && g0.HasAnyPegs && Mathf.Abs(g0.CurrentAngularSpeed) > 0.01f)
                {
                    float omega0 = g0.CurrentAngularSpeed;
                    float curPolar0 = g0.PegPolarAnglesRad[0] - g0.GearPhaseRad;
                    float travel0 = omega0 > 0f ? (curPolar0 - tr0.PowerAngle) : (tr0.PowerAngle - curPolar0);
                    travel0 = Mathf.Repeat(travel0, Mathf.PI * 2f);
                    float tSongSec = (travel0 / Mathf.Abs(omega0)) - (tr0.FirstOffsetMs * 0.001f);
                    if (tSongSec < 0.25f)
                        tSongSec += (Mathf.PI * 2f) / Mathf.Abs(omega0);

                    var exactPhases = new Dictionary<TileInstance, float>();
                    bool allExactOk = true;
                    foreach (var tr in tuneReqs)
                    {
                        if (!_slotOccupants.TryGetValue(tr.PowerSourceSlot, out var gt) || gt == null ||
                            !gt.HasGear || !gt.HasAnyPegs || Mathf.Abs(gt.CurrentAngularSpeed) <= 0.01f)
                        {
                            allExactOk = false;
                            break;
                        }
                        float omega = gt.CurrentAngularSpeed;
                        float tFirstSec = tSongSec + tr.FirstOffsetMs * 0.001f;
                        float bestDist = float.MaxValue;
                        float chosen = gt.GearPhaseRad;
                        bool found = false;
                        for (int p = 0; p < gt.PegPolarAnglesRad.Count; p++)
                        {
                            float want = gt.PegPolarAnglesRad[p] - tr.PowerAngle - omega * tFirstSec;
                            float kRev = Mathf.Round((gt.GearPhaseRad - want) / (Mathf.PI * 2f));
                            float cand = want + kRev * (Mathf.PI * 2f);
                            float dist = Mathf.Abs(cand - gt.GearPhaseRad);
                            if (dist < bestDist && DoesGearPhaseMatchTune(gt, omega, cand, tr.PowerAngle, tSongSec * 1000f, tr))
                            {
                                bestDist = dist;
                                chosen = cand;
                                found = true;
                            }
                        }
                        if (!found)
                        {
                            allExactOk = false;
                            break;
                        }
                        exactPhases[gt] = chosen;
                    }
                    if (allExactOk)
                        bestPhases = exactPhases;
                }
            }

            if (bestPhases != null)
            {
                foreach (var kv in bestPhases)
                    kv.Key.GearPhaseRad = kv.Value;
                foreach (var ht in _allTiles)
                {
                    foreach (var hn in ht.Hammers)
                        hn.LastSourceTile = null;
                }
            }
            _lastMoveTime = Time.time;
        }

        private static bool DoesGearPhaseMatchTune(TileInstance gearTile, float omega, float phaseRad, float powerAngle, float tSongMs, TuneRequirement req)
        {
            if (!gearTile.HasGear || gearTile.PegPolarAnglesRad.Count == 0 || Mathf.Abs(omega) < 0.01f)
                return req.Count == 0;
            if (req.Count == 0)
                return false;

            float periodMs = (Mathf.PI * 2f) / Mathf.Abs(omega) * 1000f;
            var strikes = new List<float>(24);
            for (int rep = -2; rep <= 3; rep++)
            {
                for (int p = 0; p < gearTile.PegPolarAnglesRad.Count; p++)
                {
                    float curPolar = gearTile.PegPolarAnglesRad[p] - phaseRad;
                    float travel = omega > 0f ? (curPolar - powerAngle) : (powerAngle - curPolar);
                    travel = Mathf.Repeat(travel, Mathf.PI * 2f);
                    strikes.Add((travel / Mathf.Abs(omega) * 1000f) + rep * periodMs);
                }
            }
            strikes.Sort();

            float tol = Mathf.Max(req.ErrorMs + 25f, 110f);
            float firstExp = tSongMs + req.FirstOffsetMs;
            float matchedFirst = float.NaN;
            float exp = firstExp;
            for (int k = 0; k < req.Count; k++)
            {
                if (k > 0) exp += req.DeltasMs[k - 1];
                float bestDiff = float.MaxValue;
                float bestS = float.NaN;
                for (int i = 0; i < strikes.Count; i++)
                {
                    float d = Mathf.Abs(strikes[i] - exp);
                    if (d <= tol && d < bestDiff)
                    {
                        bestDiff = d;
                        bestS = strikes[i];
                    }
                }
                if (float.IsNaN(bestS)) return false;
                if (k == 0) matchedFirst = bestS;
            }

            // Anchor WINDOWSIZE extra-strike check on matchedFirst so cross-bell phase tolerance never clips valid early/late strikes
            float winStart = matchedFirst;
            float winEnd = winStart + req.WindowMs;
            int strictInside = 0;
            for (int i = 0; i < strikes.Count; i++)
            {
                if (strikes[i] >= winStart - 50f && strikes[i] <= winEnd + 50f)
                    strictInside++;
            }
            return strictInside == req.Count;
        }

        private static bool DoesGearMatchTuneIntervalsAnyPhase(TileInstance gearTile, float omega, TuneRequirement req)
        {
            if (req.Count == 0)
                return !gearTile.HasGear || gearTile.PegPolarAnglesRad.Count == 0 || Mathf.Abs(omega) < 0.01f;
            if (!gearTile.HasGear || gearTile.PegPolarAnglesRad.Count == 0 || Mathf.Abs(omega) < 0.01f)
                return false;

            for (int p = 0; p < gearTile.PegPolarAnglesRad.Count; p++)
            {
                float wantPhase = gearTile.PegPolarAnglesRad[p] - req.PowerAngle - omega * (req.FirstOffsetMs * 0.001f);
                if (DoesGearPhaseMatchTune(gearTile, omega, wantPhase, req.PowerAngle, 0f, req))
                    return true;
            }
            return false;
        }

        private List<TuneRequirement> BuildTuneRequirements()
        {
            var allHammers = new List<(TileInstance tile, HammerNode node)>();
            foreach (var t in _allTiles)
            {
                foreach (var hn in t.Hammers)
                    allHammers.Add((t, hn));
            }

            var reqs = new List<TuneRequirement>();
            if (CurrentPuzzle == null) return reqs;

            foreach (var fc in CurrentPuzzle.FinishConditions)
            {
                if (!fc.Type.Equals("tune", StringComparison.OrdinalIgnoreCase)) continue;
                var tr = new TuneRequirement
                {
                    ChimeTile = fc.Tile,
                    WindowMs = fc.Extra.TryGetValue("WINDOWSIZE", out string ws) && float.TryParse(ws.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float wv) ? wv : 3000f,
                    ErrorMs = fc.Extra.TryGetValue("TIMEERROR", out string te) && float.TryParse(te.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float tv) ? tv : 100f
                };
                if (fc.Extra.TryGetValue("INTERVALS", out string ivRaw))
                {
                    var iv = ivRaw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (iv.Length > 0 && int.TryParse(iv[0], out int cnt)) tr.Count = cnt;
                    if (iv.Length > 1 && float.TryParse(iv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float fOff)) tr.FirstOffsetMs = fOff;
                    if (tr.Count > 1)
                    {
                        tr.DeltasMs = new float[tr.Count - 1];
                        for (int k = 0; k < tr.Count - 1; k++)
                        {
                            if (2 + k < iv.Length && float.TryParse(iv[2 + k], NumberStyles.Float, CultureInfo.InvariantCulture, out float dv))
                                tr.DeltasMs[k] = dv;
                        }
                    }
                }

                var fixedMatch = allHammers.Find(h => h.node.ChimeTile == tr.ChimeTile);
                if (fixedMatch.node != null)
                {
                    tr.IsDynamicChime = false;
                    tr.PowerSourceSlot = fixedMatch.node.PowerSourceSlot;
                    tr.PowerAngle = fixedMatch.node.PowerAngle;
                }
                else
                {
                    tr.IsDynamicChime = true;
                }
                reqs.Add(tr);
            }

            var dynReqs = reqs.Where(r => r.IsDynamicChime).ToList();
            if (dynReqs.Count > 0)
            {
                var dynHammers = allHammers.Where(h => h.node.DynamicChimeSlot >= 0).ToList();
                Dictionary<TuneRequirement, (int slot, int pSrc, float pAng)> bestMatched = null;
                int bestPosMatches = -1;
                for (float tRef = -1000f; tRef < 3000f; tRef += 20f)
                {
                    var used = new HashSet<HammerNode>();
                    var matched = new Dictionary<TuneRequirement, (int slot, int pSrc, float pAng)>();
                    bool allOk = true;
                    foreach (var dr in dynReqs)
                    {
                        HammerNode found = null;
                        foreach (var dh in dynHammers)
                        {
                            if (used.Contains(dh.node)) continue;
                            if (!_slotOccupants.TryGetValue(dh.node.PowerSourceSlot, out var eng) || eng == null || !eng.HasGear) continue;
                            float omega = eng.IsEngine ? eng.EngineSpeed : eng.CurrentAngularSpeed;
                            if (DoesGearPhaseMatchTune(eng, omega, 0f, dh.node.PowerAngle, tRef, dr))
                            {
                                found = dh.node;
                                break;
                            }
                        }
                        if (found == null) { allOk = false; break; }
                        used.Add(found);
                        matched[dr] = (found.DynamicChimeSlot, found.PowerSourceSlot, found.PowerAngle);
                    }
                    if (allOk)
                    {
                        int posMatches = 0;
                        foreach (var kv in matched)
                        {
                            if (kv.Key.ChimeTile >= 0 && kv.Key.ChimeTile < CurrentPuzzle.Tiles.Count &&
                                CurrentPuzzle.Tiles[kv.Key.ChimeTile].Position == kv.Value.slot)
                                posMatches++;
                        }
                        if (posMatches > bestPosMatches)
                        {
                            bestPosMatches = posMatches;
                            bestMatched = matched;
                            if (posMatches == dynReqs.Count) break;
                        }
                    }
                }
                if (bestMatched != null)
                {
                    foreach (var kv in bestMatched)
                    {
                        kv.Key.TargetDynamicSlot = kv.Value.slot;
                        kv.Key.PowerSourceSlot = kv.Value.pSrc;
                        kv.Key.PowerAngle = kv.Value.pAng;
                    }
                }
            }
            return reqs;
        }

        private static string BuildTileSignature(TileInstance t, int tileIdx, HashSet<int> targetedTiles)
        {
            if (targetedTiles.Contains(tileIdx))
                return "UNIQUE_" + tileIdx;

            var sb = new StringBuilder();
            sb.Append(t.Data?.Name ?? "").Append('|');
            if (t.HasGear)
            {
                foreach (var gl in t.GearLayers.OrderBy(g => g.Layer))
                    sb.AppendFormat("G{0}:{1}:{2};", gl.Layer, gl.Teeth, gl.SizeClass);
                sb.Append("P:");
                foreach (float pa in t.PegPolarAnglesRad)
                    sb.Append(Mathf.RoundToInt(pa * Mathf.Rad2Deg)).Append(',');
                sb.Append('|');
            }
            if (t.HasPipe)
            {
                foreach (var pl in t.PipeLayers.OrderBy(n => n.Layer))
                {
                    sb.AppendFormat("N{0}:{1}:{2}:{3}:{4}:{5}:{6}:{7}{8}{9}{10};",
                        pl.Layer, pl.IsSource ? 1 : 0, pl.SourceColor, pl.RequiredColor,
                        pl.IsEmitFire ? 1 : 0, pl.IgnoreLeaks ? 1 : 0, pl.HasLayerConnect ? 1 : 0,
                        pl.Openings[0] ? 1 : 0, pl.Openings[1] ? 1 : 0, pl.Openings[2] ? 1 : 0, pl.Openings[3] ? 1 : 0);
                }
            }
            if (t.HasChime) sb.Append("CHIME|");
            return sb.ToString();
        }

        /// <summary>
        /// Runs on a worker thread: reads only the snapshot (never the live board fields), so player input and
        /// level changes on the main thread can't change what it is looking at.
        /// </summary>
        private List<(TileInstance tile, SlideDirection dir)> FindSlideSolution(SolverSnapshot snap, CancellationToken ct = default)
        {
            var puzzle = snap.Puzzle;
            var allTiles = snap.AllTiles;
            var slotOccupants = snap.SlotOccupants;
            int slotCount = puzzle.BoardSlots.Count;
            if (slotCount == 0 || puzzle.FinishConditions.Count == 0) return null;

            var tuneReqs = snap.TuneReqs;

            var movableSlots = new List<int>();
            var slotToCompact = new Dictionary<int, int>();
            for (int s = 0; s < slotCount; s++)
            {
                if (HasMovableSlot(puzzle, s))
                {
                    slotToCompact[s] = movableSlots.Count;
                    movableSlots.Add(s);
                }
            }

            int m = movableSlots.Count;
            if (m == 0) return new List<(TileInstance, SlideDirection)>();

            var movableTiles = new List<TileInstance>();
            var tileToMovableId = new Dictionary<TileInstance, int>();
            var startBoard = new sbyte[m];
            for (int i = 0; i < m; i++) startBoard[i] = -1;

            for (int c = 0; c < m; c++)
            {
                int slotIdx = movableSlots[c];
                if (slotOccupants.TryGetValue(slotIdx, out var occ) && occ.IsMovable)
                {
                    if (movableTiles.Count >= 125) return null;
                    int tid = movableTiles.Count;
                    movableTiles.Add(occ);
                    tileToMovableId[occ] = tid;
                    startBoard[c] = (sbyte)tid;
                }
            }

            if (movableTiles.Count == 0) return null;

            int totalTiles = allTiles.Count;
            var fixedSlotOfTile = new int[totalTiles];
            var fixedOccupantOfSlot = new int[slotCount];
            for (int s = 0; s < slotCount; s++) fixedOccupantOfSlot[s] = -1;

            var movableToAllIdx = new int[movableTiles.Count];
            for (int i = 0; i < totalTiles; i++)
            {
                var t = allTiles[i];
                if (t != null && tileToMovableId.TryGetValue(t, out int mid))
                {
                    movableToAllIdx[mid] = i;
                    fixedSlotOfTile[i] = -1;
                }
                else
                {
                    int fs = t != null ? snap.TileSlots[i] : -1;
                    fixedSlotOfTile[i] = fs;
                    if (fs >= 0 && fs < slotCount)
                        fixedOccupantOfSlot[fs] = i;
                }
            }

            // Build canonical functional equivalence classes so identical wood/pipe/gear tiles collapse factorial state blowup
            var targetedTiles = new HashSet<int>();
            foreach (var fc in puzzle.FinishConditions)
                if (fc.Tile >= 0) targetedTiles.Add(fc.Tile);
            for (int i = 0; i < totalTiles; i++)
                if (allTiles[i].RequiresSteam && allTiles[i].SteamPowerTile >= 0) targetedTiles.Add(allTiles[i].SteamPowerTile);

            var sigToClass = new Dictionary<string, byte>();
            var tileClass = new byte[movableTiles.Count];
            for (int tid = 0; tid < movableTiles.Count; tid++)
            {
                string sig = BuildTileSignature(movableTiles[tid], movableToAllIdx[tid], targetedTiles);
                if (!sigToClass.TryGetValue(sig, out byte cid))
                {
                    cid = (byte)(sigToClass.Count + 1);
                    sigToClass[sig] = cid;
                }
                tileClass[tid] = cid;
            }
            int numClasses = sigToClass.Count + 1;

            SlideDirection[] allDirs = { SlideDirection.Left, SlideDirection.Right, SlideDirection.Up, SlideDirection.Down };
            int[] oppositeDir = { 1, 0, 3, 2 };
            var incomingMoves = new List<(int src, SlideDirection dir)>[m];
            var dist = new int[m, m];
            for (int i = 0; i < m; i++)
            {
                incomingMoves[i] = new List<(int, SlideDirection)>();
                for (int j = 0; j < m; j++) dist[i, j] = (i == j) ? 0 : 99;
            }

            for (int c = 0; c < m; c++)
            {
                var slot = puzzle.BoardSlots[movableSlots[c]];
                for (int d = 0; d < 4; d++)
                {
                    if (CanSlideInDirection(slot, allDirs[d]))
                    {
                        int nb = GetNeighbor(slot, allDirs[d]);
                        if (slotToCompact.TryGetValue(nb, out int nbComp))
                        {
                            incomingMoves[nbComp].Add((c, allDirs[d]));
                            dist[c, nbComp] = 1;
                        }
                    }
                }
            }
            for (int k = 0; k < m; k++)
                for (int i = 0; i < m; i++)
                    for (int j = 0; j < m; j++)
                        if (dist[i, k] + dist[k, j] < dist[i, j])
                            dist[i, j] = dist[i, k] + dist[k, j];

            // All-pairs slot distances (including fixed boundary targets) for pipe/gear/chime heuristics
            var slotDist = new int[slotCount, slotCount];
            for (int i = 0; i < slotCount; i++)
                for (int j = 0; j < slotCount; j++)
                    slotDist[i, j] = (i == j) ? 0 : 50;
            for (int s = 0; s < slotCount; s++)
            {
                var sl = puzzle.BoardSlots[s];
                int[] nb = { sl.Left, sl.Right, sl.Up, sl.Down };
                foreach (int ns in nb)
                    if (ns >= 0 && ns < slotCount) { slotDist[s, ns] = 1; slotDist[ns, s] = 1; }
            }
            for (int k = 0; k < slotCount; k++)
                for (int i = 0; i < slotCount; i++)
                    for (int j = 0; j < slotCount; j++)
                        if (slotDist[i, k] + slotDist[k, j] < slotDist[i, j])
                            slotDist[i, j] = slotDist[i, k] + slotDist[k, j];

            // Flatten PipeLayerNodes
            var nodeTileIdx = new List<int>();
            var nodeRef = new List<PipeLayerNode>();
            var tileFirstNode = new int[totalTiles];
            var tileNodeCount = new int[totalTiles];
            for (int i = 0; i < totalTiles; i++)
            {
                tileFirstNode[i] = nodeRef.Count;
                var layers = allTiles[i].PipeLayers;
                tileNodeCount[i] = layers.Count;
                for (int l = 0; l < layers.Count; l++)
                {
                    nodeTileIdx.Add(i);
                    nodeRef.Add(layers[l]);
                }
            }
            int totalNodes = nodeRef.Count;

            var slotOccupant = new int[slotCount];
            var tileSlot = new int[totalTiles];
            var nodePowered = new bool[Mathf.Max(1, totalNodes)];
            var nodeColor = new int[Mathf.Max(1, totalNodes)];
            var nodeCompId = new int[Mathf.Max(1, totalNodes)];
            var compLeaks = new List<int>(16);
            var tilePowered = new bool[totalTiles];
            var tilePressurized = new bool[totalTiles];
            var angularSpeed = new float[totalTiles];
            var gearVisited = new bool[totalTiles];
            var simQ = new Queue<int>(Mathf.Max(totalTiles, totalNodes) + 4);

            bool EvaluateBoard(sbyte[] board, out int score, out int locHeuristic)
            {
                Array.Copy(fixedOccupantOfSlot, slotOccupant, slotCount);
                for (int i = 0; i < totalTiles; i++)
                {
                    tileSlot[i] = fixedSlotOfTile[i];
                    tilePowered[i] = false;
                    tilePressurized[i] = false;
                    angularSpeed[i] = 0f;
                    gearVisited[i] = false;
                }
                for (int n = 0; n < totalNodes; n++)
                {
                    nodePowered[n] = false;
                    nodeColor[n] = 0;
                    nodeCompId[n] = -1;
                }
                for (int c = 0; c < m; c++)
                {
                    int mid = board[c];
                    if (mid >= 0)
                    {
                        int tileIdx = movableToAllIdx[mid];
                        int sIdx = movableSlots[c];
                        slotOccupant[sIdx] = tileIdx;
                        tileSlot[tileIdx] = sIdx;
                    }
                }

                // 1. Multi-layer Pipe BFS
                simQ.Clear();
                for (int n = 0; n < totalNodes; n++)
                {
                    if (nodeRef[n].IsSource)
                    {
                        nodePowered[n] = true;
                        nodeColor[n] = nodeRef[n].SourceColor;
                        simQ.Enqueue(n);
                    }
                }
                while (simQ.Count > 0)
                {
                    int curN = simQ.Dequeue();
                    int curT = nodeTileIdx[curN];
                    var curNode = nodeRef[curN];
                    int sIdx = tileSlot[curT];

                    if (curNode.HasLayerConnect)
                    {
                        int start = tileFirstNode[curT];
                        int end = start + tileNodeCount[curT];
                        for (int otherN = start; otherN < end; otherN++)
                        {
                            if (otherN == curN || !nodeRef[otherN].HasLayerConnect) continue;
                            int nextCol = nodeColor[otherN] | nodeColor[curN];
                            if (!nodePowered[otherN] || nextCol != nodeColor[otherN])
                            {
                                nodePowered[otherN] = true;
                                nodeColor[otherN] = nextCol;
                                simQ.Enqueue(otherN);
                            }
                        }
                    }

                    if (sIdx < 0 || sIdx >= slotCount) continue;
                    var slot = puzzle.BoardSlots[sIdx];
                    int[] nb = { slot.Left, slot.Right, slot.Up, slot.Down };
                    for (int d = 0; d < 4; d++)
                    {
                        if (!curNode.Openings[d] || nb[d] < 0) continue;
                        int nbT = slotOccupant[nb[d]];
                        if (nbT < 0) continue;
                        int start = tileFirstNode[nbT];
                        int end = start + tileNodeCount[nbT];
                        for (int nbN = start; nbN < end; nbN++)
                        {
                            var nbNode = nodeRef[nbN];
                            if (nbNode.Layer != curNode.Layer || !nbNode.Openings[oppositeDir[d]]) continue;
                            int nextCol = nodeColor[nbN] | nodeColor[curN];
                            if (!nodePowered[nbN] || nextCol != nodeColor[nbN])
                            {
                                nodePowered[nbN] = true;
                                nodeColor[nbN] = nextCol;
                                simQ.Enqueue(nbN);
                            }
                        }
                    }
                }

                // 2. Per-component leak count & pressurization
                int leaks = 0;
                compLeaks.Clear();
                for (int n = 0; n < totalNodes; n++)
                {
                    if (!nodePowered[n] || nodeCompId[n] >= 0) continue;
                    int cid = compLeaks.Count;
                    int cLeaks = 0;
                    nodeCompId[n] = cid;
                    simQ.Clear();
                    simQ.Enqueue(n);
                    while (simQ.Count > 0)
                    {
                        int curN = simQ.Dequeue();
                        int curT = nodeTileIdx[curN];
                        var curNode = nodeRef[curN];
                        int sIdx = tileSlot[curT];

                        if (curNode.HasLayerConnect)
                        {
                            int start = tileFirstNode[curT];
                            int end = start + tileNodeCount[curT];
                            for (int otherN = start; otherN < end; otherN++)
                            {
                                if (nodePowered[otherN] && nodeRef[otherN].HasLayerConnect && nodeCompId[otherN] < 0)
                                {
                                    nodeCompId[otherN] = cid;
                                    simQ.Enqueue(otherN);
                                }
                            }
                        }

                        if (sIdx < 0 || sIdx >= slotCount) continue;
                        var slot = puzzle.BoardSlots[sIdx];
                        int[] nb = { slot.Left, slot.Right, slot.Up, slot.Down };
                        for (int d = 0; d < 4; d++)
                        {
                            if (!curNode.Openings[d]) continue;
                            bool conn = false;
                            if (nb[d] >= 0 && slotOccupant[nb[d]] >= 0)
                            {
                                int nbT = slotOccupant[nb[d]];
                                int start = tileFirstNode[nbT];
                                int end = start + tileNodeCount[nbT];
                                for (int nbN = start; nbN < end; nbN++)
                                {
                                    if (nodeRef[nbN].Layer == curNode.Layer && nodeRef[nbN].Openings[oppositeDir[d]])
                                    {
                                        conn = true;
                                        if (nodePowered[nbN] && nodeCompId[nbN] < 0)
                                        {
                                            nodeCompId[nbN] = cid;
                                            simQ.Enqueue(nbN);
                                        }
                                    }
                                }
                            }
                            if (!conn)
                            {
                                bool isExhaustJet = curNode.IsEmitFire && (nb[d] < 0 || curNode.OpeningPositions[d].sqrMagnitude > 0.30f);
                                if (!isExhaustJet && !curNode.IgnoreLeaks)
                                {
                                    cLeaks++;
                                    leaks++;
                                }
                            }
                        }
                    }
                    compLeaks.Add(cLeaks);
                }

                for (int n = 0; n < totalNodes; n++)
                {
                    if (!nodePowered[n]) continue;
                    int ti = nodeTileIdx[n];
                    tilePowered[ti] = true;
                    int cLeaks = nodeCompId[n] >= 0 ? compLeaks[nodeCompId[n]] : 0;
                    int req = nodeRef[n].RequiredColor > 0 ? nodeRef[n].RequiredColor : allTiles[ti].RequiredColor;
                    if (cLeaks == 0 && (req <= 0 || nodeColor[n] == req))
                        tilePressurized[ti] = true;
                }

                // 3. Gear BFS (respecting 1to1 vs 2to1<->1to2 vs 3to1<->1to3 size compatibility)
                simQ.Clear();
                for (int i = 0; i < totalTiles; i++)
                {
                    var t = allTiles[i];
                    if (!t.IsEngine) continue;
                    if (t.RequiresSteam)
                    {
                        bool steamOk = false;
                        if (t.SteamPowerTile >= 0 && t.SteamPowerTile < totalTiles)
                        {
                            steamOk = tilePressurized[t.SteamPowerTile];
                        }
                        else
                        {
                            int sIdx = tileSlot[i];
                            if (sIdx >= 0 && sIdx < slotCount)
                            {
                                var slot = puzzle.BoardSlots[sIdx];
                                int[] nb = { slot.Left, slot.Right, slot.Up, slot.Down };
                                foreach (int n in nb)
                                    if (n >= 0 && slotOccupant[n] >= 0 && tilePressurized[slotOccupant[n]]) { steamOk = true; break; }
                            }
                        }
                        if (!steamOk) continue;
                        tilePowered[i] = true;
                    }
                    angularSpeed[i] = t.EngineSpeed;
                    gearVisited[i] = true;
                    simQ.Enqueue(i);
                }
                while (simQ.Count > 0)
                {
                    int cur = simQ.Dequeue();
                    int sIdx = tileSlot[cur];
                    if (sIdx < 0 || sIdx >= slotCount) continue;
                    var slot = puzzle.BoardSlots[sIdx];
                    int[] nb = { slot.Left, slot.Right, slot.Up, slot.Down };
                    var curLayers = allTiles[cur].GearLayers;
                    for (int li = 0; li < curLayers.Count; li++)
                    {
                        var gl = curLayers[li];
                        foreach (int nIdx in nb)
                        {
                            if (nIdx < 0) continue;
                            int nbTileIdx = slotOccupant[nIdx];
                            if (nbTileIdx < 0 || gearVisited[nbTileIdx] || !allTiles[nbTileIdx].HasGear) continue;
                            var nbLayers = allTiles[nbTileIdx].GearLayers;
                            for (int nli = 0; nli < nbLayers.Count; nli++)
                            {
                                var ngl = nbLayers[nli];
                                if (ngl.Layer != gl.Layer || !GearLayerNode.CanMesh(gl.SizeClass, ngl.SizeClass)) continue;
                                int safeNb = ngl.Teeth == 0 ? 1 : ngl.Teeth;
                                angularSpeed[nbTileIdx] = -angularSpeed[cur] * ((float)gl.Teeth / safeNb);
                                gearVisited[nbTileIdx] = true;
                                simQ.Enqueue(nbTileIdx);
                                break;
                            }
                        }
                    }
                }

                // 4. Evaluate finish conditions & domain heuristic
                bool allMet = true;
                int metCount = 0;
                locHeuristic = 0;

                foreach (var fc in puzzle.FinishConditions)
                {
                    if (fc.Type.Equals("noTouch", StringComparison.OrdinalIgnoreCase) ||
                        fc.Type.Equals("tune", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool pass = false;
                    if (fc.Type.Equals("speed", StringComparison.OrdinalIgnoreCase) && fc.Tile >= 0 && fc.Tile < totalTiles)
                    {
                        float spd = angularSpeed[fc.Tile];
                        string cmp = (fc.Comparison ?? "greaterThan").ToLowerInvariant();
                        pass = cmp.StartsWith("less") ? (fc.TargetValue >= 0f ? Mathf.Abs(spd) < fc.TargetValue : spd < fc.TargetValue)
                             : cmp.StartsWith("equal") ? Mathf.Abs(spd - fc.TargetValue) < 0.05f
                             : spd > fc.TargetValue;
                        if (!pass && !(cmp.StartsWith("less") && fc.TargetValue >= 0f))
                        {
                            int ts = tileSlot[fc.Tile];
                            if (ts >= 0)
                            {
                                int bestD = 15;
                                for (int i = 0; i < totalTiles; i++)
                                    if (Mathf.Abs(angularSpeed[i]) > 0.01f && tileSlot[i] >= 0)
                                        bestD = Mathf.Min(bestD, slotDist[tileSlot[i], ts]);
                                locHeuristic += bestD;
                            }
                        }
                    }
                    else if (fc.Type.Equals("location", StringComparison.OrdinalIgnoreCase) && fc.Tile >= 0 && fc.Tile < totalTiles)
                    {
                        int targetSlot = Mathf.RoundToInt(fc.TargetValue);
                        pass = tileSlot[fc.Tile] == targetSlot;
                        if (!pass && slotToCompact.TryGetValue(tileSlot[fc.Tile], out int curC) && slotToCompact.TryGetValue(targetSlot, out int dstC))
                            locHeuristic += dist[curC, dstC];
                    }
                    else if (fc.Type.Equals("tileName", StringComparison.OrdinalIgnoreCase))
                    {
                        int targetSlot = Mathf.RoundToInt(fc.TargetValue);
                        string expected = fc.Extra.TryGetValue("name", out string n) ? n : string.Empty;
                        pass = targetSlot >= 0 && targetSlot < slotCount && slotOccupant[targetSlot] >= 0 &&
                               string.Equals(allTiles[slotOccupant[targetSlot]].Data.Name, expected, StringComparison.OrdinalIgnoreCase);
                        if (!pass && slotToCompact.TryGetValue(targetSlot, out int dstC))
                        {
                            int bestD = 20;
                            for (int c = 0; c < m; c++)
                            {
                                int mid = board[c];
                                if (mid >= 0 && string.Equals(movableTiles[mid].Data.Name, expected, StringComparison.OrdinalIgnoreCase))
                                    bestD = Mathf.Min(bestD, dist[c, dstC]);
                            }
                            locHeuristic += bestD;
                        }
                    }
                    else if (fc.Type.Equals("powered", StringComparison.OrdinalIgnoreCase) && fc.Tile >= 0 && fc.Tile < totalTiles)
                    {
                        pass = tilePowered[fc.Tile];
                        if (!pass)
                        {
                            int targetPipeTile = allTiles[fc.Tile].RequiresSteam && allTiles[fc.Tile].SteamPowerTile >= 0
                                ? allTiles[fc.Tile].SteamPowerTile : fc.Tile;
                            int ts = tileSlot[targetPipeTile];
                            if (ts >= 0)
                            {
                                int bestD = 15;
                                for (int i = 0; i < totalTiles; i++)
                                    if (tilePowered[i] && tileSlot[i] >= 0)
                                        bestD = Mathf.Min(bestD, slotDist[tileSlot[i], ts]);
                                locHeuristic += bestD;
                            }
                        }
                    }
                    else if (fc.Type.Equals("pressurized", StringComparison.OrdinalIgnoreCase) && fc.Tile >= 0 && fc.Tile < totalTiles)
                    {
                        pass = tilePressurized[fc.Tile];
                        if (!pass)
                        {
                            int ts = tileSlot[fc.Tile];
                            if (ts >= 0)
                            {
                                int bestD = 15;
                                for (int i = 0; i < totalTiles; i++)
                                    if (tilePowered[i] && tileSlot[i] >= 0)
                                        bestD = Mathf.Min(bestD, slotDist[tileSlot[i], ts]);
                                locHeuristic += bestD;
                            }
                        }
                    }
                    else if (fc.Type.Equals("leakCount", StringComparison.OrdinalIgnoreCase))
                    {
                        pass = leaks <= fc.TargetValue;
                        if (!pass) locHeuristic += Mathf.RoundToInt(leaks - fc.TargetValue) * 2;
                    }
                    else continue;

                    if (pass) metCount++;
                    else allMet = false;
                }

                // Evaluate chime tune spatial & speed/peg requirements
                foreach (var tr in tuneReqs)
                {
                    bool pass = false;
                    if (tr.IsDynamicChime && tr.TargetDynamicSlot >= 0)
                    {
                        pass = tileSlot[tr.ChimeTile] == tr.TargetDynamicSlot;
                        if (!pass && slotToCompact.TryGetValue(tileSlot[tr.ChimeTile], out int c1) && slotToCompact.TryGetValue(tr.TargetDynamicSlot, out int c2))
                            locHeuristic += dist[c1, c2];
                    }
                    else if (!tr.IsDynamicChime && tr.PowerSourceSlot >= 0 && tr.PowerSourceSlot < slotCount)
                    {
                        int occ = slotOccupant[tr.PowerSourceSlot];
                        if (occ >= 0)
                            pass = DoesGearMatchTuneIntervalsAnyPhase(allTiles[occ], angularSpeed[occ], tr);
                        if (!pass)
                        {
                            int bestPegD = 15, bestPowD = 15;
                            for (int i = 0; i < totalTiles; i++)
                            {
                                if (tileSlot[i] < 0) continue;
                                if (allTiles[i].PegCount > 0 &&
                                    (DoesGearMatchTuneIntervalsAnyPhase(allTiles[i], 1.635f, tr) ||
                                     DoesGearMatchTuneIntervalsAnyPhase(allTiles[i], -1.635f, tr)))
                                    bestPegD = Mathf.Min(bestPegD, slotDist[tileSlot[i], tr.PowerSourceSlot]);
                                if (Mathf.Abs(angularSpeed[i]) > 0.01f)
                                    bestPowD = Mathf.Min(bestPowD, slotDist[tileSlot[i], tr.PowerSourceSlot]);
                            }
                            locHeuristic += (bestPegD < 15 ? bestPegD : 0) + (bestPowD < 15 ? bestPowD : 0);
                        }
                    }

                    if (pass) metCount++;
                    else allMet = false;
                }

                int connectedCount = 0, pressCount = 0;
                for (int i = 0; i < totalTiles; i++)
                {
                    if (tilePowered[i] || Mathf.Abs(angularSpeed[i]) > 0.01f) connectedCount++;
                    if (tilePressurized[i]) pressCount++;
                }
                score = metCount * 18 + pressCount * 6 + connectedCount * 2 - leaks * 3;
                return allMet;
            }

            ulong HashBoard(sbyte[] b)
            {
                ulong hash = 14695981039346656037UL;
                for (int c = 0; c < m; c++)
                {
                    byte cls = b[c] < 0 ? (byte)0 : tileClass[b[c]];
                    hash ^= (ulong)(cls + 1);
                    hash *= 1099511628211UL;
                }
                return hash;
            }

            // Discover verified goal board from SCRAMBLEMOVES (<=10 moves from solved), SCRAMBLETIME, or authored POSITION
            List<int>[] goalClassSlots = null;
            sbyte[] verifiedGoalBoard = null;
            var candidateSeeds = new List<List<int>>();
            if (puzzle.ScrambleMoves != null && puzzle.ScrambleMoves.Count == puzzle.Tiles.Count)
                candidateSeeds.Add(puzzle.ScrambleMoves);
            if (puzzle.ScrambleTime != null && puzzle.ScrambleTime.Count == puzzle.Tiles.Count)
                candidateSeeds.Add(puzzle.ScrambleTime);
            if (puzzle.Scramble != null && puzzle.Scramble.Count == puzzle.Tiles.Count)
            {
                var posList = new List<int>(puzzle.Tiles.Count);
                foreach (var td in puzzle.Tiles) posList.Add(td.Position);
                candidateSeeds.Add(posList);
            }

            foreach (var seedSlots in candidateSeeds)
            {
                if (goalClassSlots != null) break;
                var seedBoard = new sbyte[m];
                for (int c = 0; c < m; c++) seedBoard[c] = -1;
                bool validMapping = true;
                for (int tid = 0; tid < movableTiles.Count; tid++)
                {
                    int rawSlot = seedSlots[movableToAllIdx[tid]];
                    if (slotToCompact.TryGetValue(rawSlot, out int gc) && seedBoard[gc] == -1)
                        seedBoard[gc] = (sbyte)tid;
                    else { validMapping = false; break; }
                }
                if (!validMapping) continue;

                sbyte[] solvedGoal = null;
                if (EvaluateBoard(seedBoard, out int seedSc, out int seedH))
                {
                    solvedGoal = seedBoard;
                }
                else
                {
                    var mStates = new List<sbyte[]> { seedBoard };
                    var mG = new List<int> { 0 };
                    var mVis = new HashSet<ulong> { HashBoard(seedBoard) };
                    var mHeap = new List<(int prio, int idx)> { (seedH * 4 - seedSc * 2, 0) };

                    void MPush(int pr, int id)
                    {
                        mHeap.Add((pr, id));
                        int hi = mHeap.Count - 1;
                        while (hi > 0)
                        {
                            int hp = (hi - 1) >> 1;
                            if (mHeap[hp].prio <= mHeap[hi].prio) break;
                            (mHeap[hp], mHeap[hi]) = (mHeap[hi], mHeap[hp]);
                            hi = hp;
                        }
                    }
                    int MPop()
                    {
                        int res = mHeap[0].idx;
                        int last = mHeap.Count - 1;
                        mHeap[0] = mHeap[last];
                        mHeap.RemoveAt(last);
                        int hi = 0;
                        while (true)
                        {
                            int l = (hi << 1) + 1, r = l + 1;
                            if (l >= mHeap.Count) break;
                            int best = (r < mHeap.Count && mHeap[r].prio < mHeap[l].prio) ? r : l;
                            if (mHeap[hi].prio <= mHeap[best].prio) break;
                            (mHeap[hi], mHeap[best]) = (mHeap[best], mHeap[hi]);
                            hi = best;
                        }
                        return res;
                    }

                    while (mHeap.Count > 0 && mStates.Count < 12000 && solvedGoal == null)
                    {
                        int ci = MPop();
                        var cb = mStates[ci];
                        int cg = mG[ci];
                        for (int ec = 0; ec < m && solvedGoal == null; ec++)
                        {
                            if (cb[ec] != -1) continue;
                            foreach (var (sc, _) in incomingMoves[ec])
                            {
                                if (cb[sc] < 0) continue;
                                var nb = (sbyte[])cb.Clone();
                                nb[ec] = cb[sc];
                                nb[sc] = -1;
                                if (!mVis.Add(HashBoard(nb))) continue;
                                if (EvaluateBoard(nb, out int nSc, out int nH)) { solvedGoal = nb; break; }
                                int ni = mStates.Count;
                                mStates.Add(nb);
                                mG.Add(cg + 1);
                                MPush((cg + 1) * 2 + nH * 5 - nSc * 2, ni);
                            }
                        }
                    }
                }

                if (solvedGoal != null)
                {
                    bool classCountsMatch = true;
                    var compVisited = new bool[m];
                    for (int root = 0; root < m && classCountsMatch; root++)
                    {
                        if (compVisited[root]) continue;
                        var comp = new List<int>();
                        for (int j = 0; j < m; j++)
                            if (dist[root, j] < 99 || dist[j, root] < 99) { compVisited[j] = true; comp.Add(j); }
                        var cntStart = new int[numClasses];
                        var cntGoal = new int[numClasses];
                        foreach (int c in comp)
                        {
                            cntStart[startBoard[c] < 0 ? 0 : tileClass[startBoard[c]]]++;
                            cntGoal[solvedGoal[c] < 0 ? 0 : tileClass[solvedGoal[c]]]++;
                        }
                        for (int k = 0; k < numClasses; k++)
                            if (cntStart[k] != cntGoal[k]) { classCountsMatch = false; break; }
                    }
                    if (!classCountsMatch) continue;

                    verifiedGoalBoard = solvedGoal;
                    goalClassSlots = new List<int>[numClasses];
                    for (int k = 0; k < numClasses; k++) goalClassSlots[k] = new List<int>();
                    for (int c = 0; c < m; c++)
                        if (solvedGoal[c] >= 0) goalClassSlots[tileClass[solvedGoal[c]]].Add(c);
                }
            }

            if (EvaluateBoard(startBoard, out int score0, out int locH0))
                return new List<(TileInstance, SlideDirection)>();

            // Precompute outgoing edges (inverse of incomingMoves) and collinear multi-tile push/pull rays
            var outgoingAll = new List<(int dst, SlideDirection dir)>[m];
            for (int c = 0; c < m; c++) outgoingAll[c] = new List<(int, SlideDirection)>();
            for (int dst = 0; dst < m; dst++)
                foreach (var (src, dir) in incomingMoves[dst])
                    outgoingAll[src].Add((dst, dir));

            var pushRays = new List<(SlideDirection dir, int[] ray)>[m];
            var pullRays = new List<(SlideDirection dir, int[] ray)>[m];
            for (int ec = 0; ec < m; ec++)
            {
                pushRays[ec] = new List<(SlideDirection, int[])>();
                foreach (var inc in incomingMoves[ec])
                {
                    var dir = inc.dir;
                    var ray = new List<int>();
                    var seenRay = new HashSet<int> { ec };
                    int cur = ec;
                    while (true)
                    {
                        int prev = -1;
                        foreach (var pInc in incomingMoves[cur])
                            if (pInc.dir == dir) { prev = pInc.src; break; }
                        if (prev < 0 || !seenRay.Add(prev)) break;
                        ray.Add(prev);
                        cur = prev;
                    }
                    if (ray.Count > 0)
                        pushRays[ec].Add((dir, ray.ToArray()));
                }

                pullRays[ec] = new List<(SlideDirection, int[])>();
                foreach (var outE in outgoingAll[ec])
                {
                    var dir = outE.dir;
                    var ray = new List<int>();
                    var seenRay = new HashSet<int> { ec };
                    int cur = ec;
                    while (true)
                    {
                        int nxt = -1;
                        foreach (var nOut in outgoingAll[cur])
                            if (nOut.dir == dir) { nxt = nOut.dst; break; }
                        if (nxt < 0 || !seenRay.Add(nxt)) break;
                        ray.Add(nxt);
                        cur = nxt;
                    }
                    if (ray.Count > 0)
                        pullRays[ec].Add((dir, ray.ToArray()));
                }
            }

            List<(TileInstance, SlideDirection)> compFallbackSol = null;
            // Connected-Component Decomposition + Multi-Tile Bidirectional Meet-in-the-Middle + Sequential Leaf-Peeling Router
            if (verifiedGoalBoard != null)
            {
                EvaluateBoard(verifiedGoalBoard, out _, out _);
                bool hasZeroSpeedFc = puzzle.FinishConditions.Exists(fc =>
                    fc.Type.Equals("speed", StringComparison.OrdinalIgnoreCase) &&
                    (fc.Comparison ?? "").StartsWith("less", StringComparison.OrdinalIgnoreCase) &&
                    fc.TargetValue >= 0f);

                var goalClsAtSlot = new byte[m];
                var isEssentialSlot = new bool[m];
                for (int c = 0; c < m; c++)
                {
                    int gTid = verifiedGoalBoard[c];
                    goalClsAtSlot[c] = gTid < 0 ? (byte)0 : tileClass[gTid];
                    if (hasZeroSpeedFc)
                    {
                        isEssentialSlot[c] = true;
                    }
                    else if (gTid >= 0)
                    {
                        int allIdx = movableToAllIdx[gTid];
                        if (tilePowered[allIdx] || Mathf.Abs(angularSpeed[allIdx]) > 0.01f ||
                            targetedTiles.Contains(allIdx) || allTiles[allIdx].PegCount > 0 ||
                            allTiles[allIdx].HasChime || !string.IsNullOrEmpty(allTiles[allIdx].Data?.Name))
                            isEssentialSlot[c] = true;
                    }
                }

                var compSeen = new bool[m];
                var components = new List<List<int>>();
                for (int i = 0; i < m; i++)
                {
                    if (compSeen[i]) continue;
                    var comp = new List<int>();
                    for (int j = 0; j < m; j++)
                        if (dist[i, j] < 99 || dist[j, i] < 99) { compSeen[j] = true; comp.Add(j); }
                    components.Add(comp);
                }

                if (components.Count > 1 || m >= 40)
                {
                    var workingBoard = (sbyte[])startBoard.Clone();
                    var totalMoves = new List<(TileInstance, SlideDirection)>();
                    bool allCompsSolved = true;

                    foreach (var comp in components)
                    {
                        bool alreadyDone = true;
                        foreach (int c in comp)
                        {
                            if (!isEssentialSlot[c]) continue;
                            byte curCls = workingBoard[c] < 0 ? (byte)0 : tileClass[workingBoard[c]];
                            if (curCls != goalClsAtSlot[c]) { alreadyDone = false; break; }
                        }
                        if (alreadyDone) continue;

                        var locked = new bool[m];
                        for (int c = 0; c < m; c++) locked[c] = true;
                        foreach (int c in comp) locked[c] = false;

                        bool RunSubSearch(Func<sbyte[], bool> isGoalFn, Func<sbyte[], int> hFn, int weight, int budget)
                        {
                            if (isGoalFn(workingBoard)) return true;
                            ulong HashComp(sbyte[] b)
                            {
                                ulong h = 14695981039346656037UL;
                                for (int ci = 0; ci < comp.Count; ci++)
                                {
                                    int s = comp[ci];
                                    byte cls = b[s] < 0 ? (byte)0 : tileClass[b[s]];
                                    h ^= (ulong)(cls + 1);
                                    h *= 1099511628211UL;
                                }
                                return h;
                            }

                            var sList = new List<sbyte[]> { (sbyte[])workingBoard.Clone() };
                            var pList = new List<int> { -1 };
                            var mTid = new List<int> { -1 };
                            var mDir = new List<SlideDirection> { SlideDirection.Left };
                            var gList = new List<int> { 0 };
                            var vis = new HashSet<ulong> { HashComp(workingBoard) };
                            var hp = new List<(int prio, int idx)> { (hFn(workingBoard) * weight, 0) };

                            void HPush(int pr, int id)
                            {
                                hp.Add((pr, id));
                                int hi = hp.Count - 1;
                                while (hi > 0)
                                {
                                    int par = (hi - 1) >> 1;
                                    if (hp[par].prio <= hp[hi].prio) break;
                                    (hp[par], hp[hi]) = (hp[hi], hp[par]);
                                    hi = par;
                                }
                            }
                            int HPop()
                            {
                                int res = hp[0].idx;
                                int last = hp.Count - 1;
                                hp[0] = hp[last];
                                hp.RemoveAt(last);
                                int hi = 0;
                                while (true)
                                {
                                    int l = (hi << 1) + 1, r = l + 1;
                                    if (l >= hp.Count) break;
                                    int best = (r < hp.Count && hp[r].prio < hp[l].prio) ? r : l;
                                    if (hp[hi].prio <= hp[best].prio) break;
                                    (hp[hi], hp[best]) = (hp[best], hp[hi]);
                                    hi = best;
                                }
                                return res;
                            }

                            int hit = -1;
                            while (hp.Count > 0 && sList.Count < budget && hit < 0)
                            {
                                if (ct.IsCancellationRequested) return false;
                                int curI = HPop();
                                var cb = sList[curI];
                                int cg = gList[curI];
                                for (int ci = 0; ci < comp.Count && hit < 0; ci++)
                                {
                                    int ec = comp[ci];
                                    if (locked[ec] || cb[ec] != -1) continue;
                                    foreach (var (dir, ray) in pushRays[ec])
                                    {
                                        for (int len = 1; len <= ray.Length; len++)
                                        {
                                            int far = ray[len - 1];
                                            if (locked[far] || cb[far] < 0) break;
                                            var nb = (sbyte[])cb.Clone();
                                            nb[ec] = cb[ray[0]];
                                            for (int k = 1; k < len; k++) nb[ray[k - 1]] = cb[ray[k]];
                                            nb[far] = -1;
                                            if (!vis.Add(HashComp(nb))) continue;
                                            int ni = sList.Count;
                                            sList.Add(nb);
                                            pList.Add(curI);
                                            mTid.Add(cb[far]);
                                            mDir.Add(dir);
                                            gList.Add(cg + 1);
                                            if (isGoalFn(nb)) { hit = ni; break; }
                                            HPush((cg + 1) + hFn(nb) * weight, ni);
                                        }
                                        if (hit >= 0) break;
                                    }
                                }
                            }
                            if (hit < 0) return false;

                            var seg = new List<(TileInstance, SlideDirection)>();
                            for (int tr = hit; tr > 0; tr = pList[tr])
                                seg.Add((movableTiles[mTid[tr]], mDir[tr]));
                            seg.Reverse();
                            totalMoves.AddRange(seg);
                            Array.Copy(sList[hit], workingBoard, m);
                            return true;
                        }

                        bool solvedDirect = false;
                        if (comp.Count <= 20)
                        {
                            var compTargets = new List<int>[numClasses];
                            for (int k = 0; k < numClasses; k++) compTargets[k] = new List<int>();
                            foreach (int c in comp) if (isEssentialSlot[c] && goalClsAtSlot[c] > 0) compTargets[goalClsAtSlot[c]].Add(c);
                            var usedComp = new bool[m];

                            solvedDirect = RunSubSearch(
                                b =>
                                {
                                    foreach (int c in comp)
                                        if (isEssentialSlot[c] && (b[c] < 0 ? 0 : tileClass[b[c]]) != goalClsAtSlot[c]) return false;
                                    return true;
                                },
                                b =>
                                {
                                    foreach (int c in comp) usedComp[c] = false;
                                    int h = 0;
                                    foreach (int c in comp)
                                        if (isEssentialSlot[c] && b[c] >= 0 && goalClsAtSlot[c] == tileClass[b[c]]) usedComp[c] = true;
                                    foreach (int c in comp)
                                    {
                                        if (b[c] < 0) continue;
                                        byte cls = tileClass[b[c]];
                                        if (isEssentialSlot[c] && goalClsAtSlot[c] == cls) continue;
                                        var targets = compTargets[cls];
                                        if (targets.Count == 0) continue;
                                        int bd = 99, bs = -1;
                                        foreach (int gs in targets)
                                            if (!usedComp[gs] && dist[c, gs] < bd) { bd = dist[c, gs]; bs = gs; }
                                        if (bs >= 0) { usedComp[bs] = true; h += bd; }
                                    }
                                    return h;
                                },
                                1, 30000);

                            // Multi-Tile Bidirectional Meet-in-the-Middle fallback for high-diameter faces (e.g. End Credits)
                            if (!solvedDirect)
                            {
                                var outgoing = new List<(int dst, SlideDirection dir)>[m];
                                for (int k = 0; k < m; k++) outgoing[k] = new List<(int, SlideDirection)>();
                                foreach (int dstC in comp)
                                {
                                    foreach (var (src, dir) in incomingMoves[dstC])
                                        if (!locked[src]) outgoing[src].Add((dstC, dir));
                                }

                                ulong HashExactComp(sbyte[] b)
                                {
                                    ulong h = 14695981039346656037UL;
                                    for (int ci = 0; ci < comp.Count; ci++)
                                    {
                                        int s = comp[ci];
                                        byte cls = b[s] < 0 ? (byte)0 : tileClass[b[s]];
                                        h ^= (ulong)(cls + 1);
                                        h *= 1099511628211UL;
                                    }
                                    return h;
                                }

                                bool CompEssentialMet(sbyte[] b)
                                {
                                    for (int ci = 0; ci < comp.Count; ci++)
                                    {
                                        int s = comp[ci];
                                        if (!isEssentialSlot[s]) continue;
                                        byte curCls = b[s] < 0 ? (byte)0 : tileClass[b[s]];
                                        if (curCls != goalClsAtSlot[s]) return false;
                                    }
                                    return true;
                                }

                                var fStates = new List<sbyte[]> { (sbyte[])workingBoard.Clone() };
                                var fPar = new List<int> { -1 };
                                var fPushSlot = new List<int> { -1 };
                                var fDir = new List<SlideDirection> { SlideDirection.Left };
                                var fMap = new Dictionary<ulong, int>();
                                ulong hStart = HashExactComp(workingBoard);
                                fMap[hStart] = 0;

                                var bGoalInit = (sbyte[])workingBoard.Clone();
                                foreach (int s in comp) bGoalInit[s] = verifiedGoalBoard[s];
                                var bStates = new List<sbyte[]> { bGoalInit };
                                var bPar = new List<int> { -1 };
                                var bFwdPushSlot = new List<int> { -1 };
                                var bFwdDir = new List<SlideDirection> { SlideDirection.Left };
                                var bMap = new Dictionary<ulong, int>();
                                ulong hGoal = HashExactComp(bGoalInit);
                                bMap[hGoal] = 0;

                                int meetF = hStart == hGoal ? 0 : -1;
                                int meetB = hStart == hGoal ? 0 : -1;
                                int essHitF = -1;
                                int fHead = 0, bHead = 0;

                                while (meetF < 0 && essHitF < 0 && fHead < fStates.Count && bHead < bStates.Count && (fStates.Count + bStates.Count) < 160000)
                                {
                                    if (ct.IsCancellationRequested) return null;
                                    if (fStates.Count - fHead <= bStates.Count - bHead)
                                    {
                                        var cb = fStates[fHead];
                                        int curI = fHead++;
                                        for (int ci = 0; ci < comp.Count && meetF < 0 && essHitF < 0; ci++)
                                        {
                                            int ec = comp[ci];
                                            if (cb[ec] != -1) continue;
                                            foreach (var (dir, ray) in pushRays[ec])
                                            {
                                                for (int len = 1; len <= ray.Length; len++)
                                                {
                                                    int far = ray[len - 1];
                                                    if (locked[far] || cb[far] < 0) break;
                                                    var nb = (sbyte[])cb.Clone();
                                                    nb[ec] = cb[ray[0]];
                                                    for (int k = 1; k < len; k++) nb[ray[k - 1]] = cb[ray[k]];
                                                    nb[far] = -1;
                                                    ulong nh = HashExactComp(nb);
                                                    if (fMap.ContainsKey(nh)) continue;
                                                    int ni = fStates.Count;
                                                    fStates.Add(nb); fPar.Add(curI); fPushSlot.Add(far); fDir.Add(dir);
                                                    fMap[nh] = ni;
                                                    if (CompEssentialMet(nb)) { essHitF = ni; break; }
                                                    if (bMap.TryGetValue(nh, out int bi)) { meetF = ni; meetB = bi; break; }
                                                }
                                                if (meetF >= 0 || essHitF >= 0) break;
                                            }
                                        }
                                    }
                                    else
                                    {
                                        var cb = bStates[bHead];
                                        int curI = bHead++;
                                        for (int ci = 0; ci < comp.Count && meetF < 0; ci++)
                                        {
                                            int emptyS = comp[ci];
                                            if (cb[emptyS] != -1) continue;
                                            foreach (var (dir, ray) in pullRays[emptyS])
                                            {
                                                for (int len = 1; len <= ray.Length; len++)
                                                {
                                                    int far = ray[len - 1];
                                                    if (locked[far] || cb[far] < 0) break;
                                                    var prevB = (sbyte[])cb.Clone();
                                                    prevB[emptyS] = cb[ray[0]];
                                                    for (int k = 1; k < len; k++) prevB[ray[k - 1]] = cb[ray[k]];
                                                    prevB[far] = -1;
                                                    ulong nh = HashExactComp(prevB);
                                                    if (bMap.ContainsKey(nh)) continue;
                                                    int ni = bStates.Count;
                                                    bStates.Add(prevB); bPar.Add(curI); bFwdPushSlot.Add(emptyS); bFwdDir.Add(dir);
                                                    bMap[nh] = ni;
                                                    if (fMap.TryGetValue(nh, out int fi)) { meetF = fi; meetB = ni; break; }
                                                }
                                                if (meetF >= 0) break;
                                            }
                                        }
                                    }
                                }

                                if (essHitF >= 0) { meetF = essHitF; meetB = 0; }
                                if (meetF >= 0)
                                {
                                    void ApplyCompPush(int pushSlot, SlideDirection dir)
                                    {
                                        sbyte pushedTid = workingBoard[pushSlot];
                                        totalMoves.Add((movableTiles[pushedTid], dir));
                                        var chain = new List<int> { pushSlot };
                                        int cur = pushSlot;
                                        while (true)
                                        {
                                            int nxt = -1;
                                            foreach (var o in outgoing[cur]) if (o.dir == dir) { nxt = o.dst; break; }
                                            if (nxt < 0) break;
                                            if (workingBoard[nxt] == -1)
                                            {
                                                for (int k = chain.Count - 1; k >= 0; k--)
                                                {
                                                    int fromS = chain[k];
                                                    int toS = (k == chain.Count - 1) ? nxt : chain[k + 1];
                                                    workingBoard[toS] = workingBoard[fromS];
                                                    workingBoard[fromS] = -1;
                                                }
                                                break;
                                            }
                                            chain.Add(nxt);
                                            cur = nxt;
                                        }
                                    }

                                    var fwdChain = new List<int>();
                                    for (int cur = meetF; cur > 0; cur = fPar[cur]) fwdChain.Add(cur);
                                    fwdChain.Reverse();
                                    foreach (int step in fwdChain) ApplyCompPush(fPushSlot[step], fDir[step]);
                                    for (int cur = meetB; cur > 0; cur = bPar[cur]) ApplyCompPush(bFwdPushSlot[cur], bFwdDir[cur]);
                                    solvedDirect = true;
                                }
                            }
                        }

                        if (!solvedDirect)
                        {
                            // Articulation-safe sequential leaf-peeling router for 60-slot Rocketship I & II
                            int emptyInComp = 0;
                            foreach (int c in comp) if (workingBoard[c] == -1) emptyInComp++;
                            int minCoreSize = Mathf.Max(7, emptyInComp + 5);

                            int rootSlot = comp[0];
                            int bestDeg = -1;
                            foreach (int c in comp)
                            {
                                if (goalClsAtSlot[c] == 0 && incomingMoves[c].Count > bestDeg)
                                {
                                    bestDeg = incomingMoves[c].Count;
                                    rootSlot = c;
                                }
                            }

                            var lockOrder = new List<int>();
                            var unlockedSet = new HashSet<int>(comp);

                            bool KeepsUnlockedConnected(int candidate)
                            {
                                int startNode = -1;
                                foreach (int u in unlockedSet) if (u != candidate) { startNode = u; break; }
                                if (startNode < 0) return true;
                                var q = new Queue<int>();
                                var seen = new HashSet<int> { startNode };
                                q.Enqueue(startNode);
                                while (q.Count > 0)
                                {
                                    int cur = q.Dequeue();
                                    foreach (var (nb, _) in incomingMoves[cur])
                                    {
                                        if (nb != candidate && unlockedSet.Contains(nb) && seen.Add(nb))
                                            q.Enqueue(nb);
                                    }
                                }
                                return seen.Count == unlockedSet.Count - 1;
                            }

                            while (unlockedSet.Count > minCoreSize)
                            {
                                var bfsD = new Dictionary<int, int>();
                                var bq = new Queue<int>();
                                int seed = unlockedSet.Contains(rootSlot) ? rootSlot : unlockedSet.First();
                                bfsD[seed] = 0;
                                bq.Enqueue(seed);
                                while (bq.Count > 0)
                                {
                                    int cur = bq.Dequeue();
                                    foreach (var (nb, _) in incomingMoves[cur])
                                    {
                                        if (unlockedSet.Contains(nb) && !bfsD.ContainsKey(nb))
                                        {
                                            bfsD[nb] = bfsD[cur] + 1;
                                            bq.Enqueue(nb);
                                        }
                                    }
                                }

                                int pick = -1, bestScore = -999999;
                                foreach (int u in unlockedSet)
                                {
                                    if (u == rootSlot || goalClsAtSlot[u] == 0) continue;
                                    if (!KeepsUnlockedConnected(u)) continue;
                                    int degU = 0;
                                    foreach (var (nb, _) in incomingMoves[u]) if (unlockedSet.Contains(nb)) degU++;
                                    int sc = (bfsD.TryGetValue(u, out int bd) ? bd : 0) * 10 - degU * 3;
                                    if (sc > bestScore) { bestScore = sc; pick = u; }
                                }
                                if (pick < 0) break;

                                byte wantCls = goalClsAtSlot[pick];
                                var uDistToPick = new int[m];
                                for (int k = 0; k < m; k++) uDistToPick[k] = 50;
                                uDistToPick[pick] = 0;
                                bq.Clear();
                                bq.Enqueue(pick);
                                while (bq.Count > 0)
                                {
                                    int cur = bq.Dequeue();
                                    foreach (var (nb, _) in incomingMoves[cur])
                                    {
                                        if (!locked[nb] && uDistToPick[nb] > uDistToPick[cur] + 1)
                                        {
                                            uDistToPick[nb] = uDistToPick[cur] + 1;
                                            bq.Enqueue(nb);
                                        }
                                    }
                                }

                                bool placed = RunSubSearch(
                                    b => b[pick] >= 0 && tileClass[b[pick]] == wantCls,
                                    b =>
                                    {
                                        if (b[pick] >= 0 && tileClass[b[pick]] == wantCls) return 0;
                                        int bestTileD = 50, bestTilePos = -1;
                                        for (int ci = 0; ci < comp.Count; ci++)
                                        {
                                            int s = comp[ci];
                                            if (!locked[s] && b[s] >= 0 && tileClass[b[s]] == wantCls && uDistToPick[s] < bestTileD)
                                            {
                                                bestTileD = uDistToPick[s];
                                                bestTilePos = s;
                                            }
                                        }
                                        int emptyToTile = 10;
                                        if (bestTilePos >= 0)
                                        {
                                            for (int ci = 0; ci < comp.Count; ci++)
                                            {
                                                int s = comp[ci];
                                                if (!locked[s] && b[s] == -1)
                                                    emptyToTile = Mathf.Min(emptyToTile, dist[s, bestTilePos]);
                                            }
                                        }
                                        return bestTileD * 4 + emptyToTile;
                                    },
                                    3, 12000);

                                if (!placed && lockOrder.Count > 0)
                                {
                                    int prev = lockOrder[lockOrder.Count - 1];
                                    locked[prev] = false;
                                    unlockedSet.Add(prev);
                                    lockOrder.RemoveAt(lockOrder.Count - 1);
                                    byte prevCls = goalClsAtSlot[prev];
                                    placed = RunSubSearch(
                                        b => b[prev] >= 0 && tileClass[b[prev]] == prevCls && b[pick] >= 0 && tileClass[b[pick]] == wantCls,
                                        b =>
                                        {
                                            int d1 = (b[prev] >= 0 && tileClass[b[prev]] == prevCls) ? 0 : 6;
                                            int d2 = (b[pick] >= 0 && tileClass[b[pick]] == wantCls) ? 0 : 6;
                                            return d1 + d2;
                                        },
                                        4, 25000);
                                    if (placed)
                                    {
                                        locked[prev] = true;
                                        unlockedSet.Remove(prev);
                                        lockOrder.Add(prev);
                                    }
                                }

                                if (!placed) { allCompsSolved = false; break; }
                                locked[pick] = true;
                                unlockedSet.Remove(pick);
                                lockOrder.Add(pick);
                            }

                            if (allCompsSolved)
                            {
                                var remSlots = unlockedSet.ToList();
                                var remTargets = new List<int>[numClasses];
                                for (int k = 0; k < numClasses; k++) remTargets[k] = new List<int>();
                                foreach (int c in remSlots) if (goalClsAtSlot[c] > 0) remTargets[goalClsAtSlot[c]].Add(c);
                                var usedRem = new bool[m];

                                bool coreOk = RunSubSearch(
                                    b =>
                                    {
                                        foreach (int c in remSlots)
                                            if ((b[c] < 0 ? 0 : tileClass[b[c]]) != goalClsAtSlot[c]) return false;
                                        return true;
                                    },
                                    b =>
                                    {
                                        foreach (int c in remSlots) usedRem[c] = false;
                                        int h = 0;
                                        foreach (int c in remSlots)
                                            if (b[c] >= 0 && goalClsAtSlot[c] == tileClass[b[c]]) usedRem[c] = true;
                                        foreach (int c in remSlots)
                                        {
                                            if (b[c] < 0) continue;
                                            byte cls = tileClass[b[c]];
                                            if (goalClsAtSlot[c] == cls) continue;
                                            int bd = 99, bs = -1;
                                            foreach (int gs in remTargets[cls])
                                                if (!usedRem[gs] && dist[c, gs] < bd) { bd = dist[c, gs]; bs = gs; }
                                            if (bs >= 0) { usedRem[bs] = true; h += bd; }
                                        }
                                        return h;
                                    },
                                    5, 60000);
                                if (!coreOk) allCompsSolved = false;
                            }
                            if (!allCompsSolved) break;
                        }
                        if (EvaluateBoard(workingBoard, out _, out _)) break;
                    }

                    if (allCompsSolved && EvaluateBoard(workingBoard, out _, out _))
                    {
                        if (snap.ScrambleMode != ScrambleKind.Moves || totalMoves.Count <= MovesChallengeLimit)
                            return totalMoves;
                        compFallbackSol = totalMoves;
                    }
                }
            }

            // General single-component equivalence-class heuristic + quadratic tie-breaker
            var usedGoalSlot = new bool[m];
            (int h, int sq) ComputeGoalDist2(sbyte[] b)
            {
                if (goalClassSlots == null) return (0, 0);
                Array.Clear(usedGoalSlot, 0, m);
                int h = 0, sq = 0;
                for (int c = 0; c < m; c++)
                {
                    int tid = b[c];
                    if (tid < 0) continue;
                    var targets = goalClassSlots[tileClass[tid]];
                    for (int ti = 0; ti < targets.Count; ti++)
                        if (targets[ti] == c) { usedGoalSlot[c] = true; break; }
                }
                for (int c = 0; c < m; c++)
                {
                    int tid = b[c];
                    if (tid < 0) continue;
                    var targets = goalClassSlots[tileClass[tid]];
                    bool already = false;
                    for (int ti = 0; ti < targets.Count; ti++)
                        if (targets[ti] == c) { already = true; break; }
                    if (already) continue;

                    int bestD = 99, bestS = -1;
                    for (int ti = 0; ti < targets.Count; ti++)
                    {
                        int gs = targets[ti];
                        if (!usedGoalSlot[gs] && dist[c, gs] < bestD) { bestD = dist[c, gs]; bestS = gs; }
                    }
                    if (bestS >= 0) { usedGoalSlot[bestS] = true; h += bestD; sq += bestD * bestD; }
                }
                return (h, sq);
            }

            // Helper: True Multi-Tile Line-Push A* (1 collinear push of any length = cost +1)
            List<(TileInstance, SlideDirection)> RunMultiTileAStar(int weight, int maxStates, int maxDepth)
            {
                var st = new List<sbyte[]>();
                var par = new List<int>();
                var mTid = new List<int>();
                var mDir = new List<SlideDirection>();
                var gArr = new List<int>();
                var bestGMap = new Dictionary<ulong, int>();
                var hp = new List<(int prio, int idx)>();

                void HpPush(int pr, int idx2)
                {
                    hp.Add((pr, idx2));
                    int k = hp.Count - 1;
                    while (k > 0)
                    {
                        int prt = (k - 1) >> 1;
                        if (hp[prt].prio <= hp[k].prio) break;
                        (hp[prt], hp[k]) = (hp[k], hp[prt]);
                        k = prt;
                    }
                }
                int HpPop()
                {
                    int res = hp[0].idx;
                    int last = hp.Count - 1;
                    hp[0] = hp[last];
                    hp.RemoveAt(last);
                    int k = 0;
                    while (true)
                    {
                        int l = (k << 1) + 1, r = l + 1;
                        if (l >= hp.Count) break;
                        int best = (r < hp.Count && hp[r].prio < hp[l].prio) ? r : l;
                        if (hp[k].prio <= hp[best].prio) break;
                        (hp[k], hp[best]) = (hp[best], hp[k]);
                        k = best;
                    }
                    return res;
                }

                bool hg = goalClassSlots != null;
                bool huge = m >= 45 && hg;

                st.Add(startBoard);
                par.Add(-1);
                mTid.Add(-1);
                mDir.Add(SlideDirection.Left);
                gArr.Add(0);
                bestGMap[HashBoard(startBoard)] = 0;
                var g0 = hg ? ComputeGoalDist2(startBoard) : (h: locH0, sq: 0);
                int pr0 = huge ? (g0.h * 32 + g0.sq)
                        : hg ? (g0.h * weight)
                        : (g0.h * weight - score0 * 2);
                HpPush(pr0, 0);

                int fIdx = -1;
                int bestSolG = maxDepth > 0 ? maxDepth + 1 : int.MaxValue;

                while (hp.Count > 0 && st.Count < maxStates)
                {
                    if (ct.IsCancellationRequested) return null;
                    int curIdx = HpPop();
                    int curG = gArr[curIdx];
                    if (curG >= bestSolG - 1) continue;
                    var curB = st[curIdx];
                    if (bestGMap.TryGetValue(HashBoard(curB), out int recG) && curG > recG) continue;

                    for (int emptyC = 0; emptyC < m; emptyC++)
                    {
                        if (curB[emptyC] != -1) continue;
                        foreach (var (dir, ray) in pushRays[emptyC])
                        {
                            for (int len = 1; len <= ray.Length; len++)
                            {
                                int farthest = ray[len - 1];
                                int pushedTid = curB[farthest];
                                if (pushedTid < 0) break;

                                var nextB = (sbyte[])curB.Clone();
                                nextB[emptyC] = curB[ray[0]];
                                for (int k = 1; k < len; k++) nextB[ray[k - 1]] = curB[ray[k]];
                                nextB[farthest] = -1;

                                int ng = curG + 1;
                                ulong hsh = HashBoard(nextB);
                                if (bestGMap.TryGetValue(hsh, out int oldG) && oldG <= ng) continue;
                                bestGMap[hsh] = ng;

                                int nIdx = st.Count;
                                st.Add(nextB);
                                par.Add(curIdx);
                                mTid.Add(pushedTid);
                                mDir.Add(dir);
                                gArr.Add(ng);

                                if (EvaluateBoard(nextB, out int evSc, out int evH))
                                {
                                    if (ng < bestSolG) { bestSolG = ng; fIdx = nIdx; }
                                    if (weight > 1 || maxDepth > 0) break;
                                    continue;
                                }

                                if (ng >= bestSolG - 1) continue;

                                int prio;
                                if (huge)
                                {
                                    var gd = ComputeGoalDist2(nextB);
                                    prio = ng * 16 + gd.h * 32 + gd.sq;
                                }
                                else if (hg)
                                {
                                    var gd = ComputeGoalDist2(nextB);
                                    prio = ng * 2 + gd.h * weight;
                                }
                                else
                                {
                                    prio = ng * 2 + evH * weight - evSc * 2;
                                }
                                HpPush(prio, nIdx);
                            }
                            if (fIdx >= 0 && (weight > 1 || maxDepth > 0)) break;
                        }
                        if (fIdx >= 0 && (weight > 1 || maxDepth > 0)) break;
                    }
                    if (fIdx >= 0 && (weight > 1 || maxDepth > 0)) break;
                }

                if (fIdx < 0) return null;
                var resSol = new List<(TileInstance, SlideDirection)>();
                for (int t2 = fIdx; t2 > 0; t2 = par[t2])
                    resSol.Add((movableTiles[mTid[t2]], mDir[t2]));
                resSol.Reverse();
                return resSol;
            }

            // Helper: Exact Multi-Tile Bidirectional BFS when all non-essential tiles in a single component are identical
            List<(TileInstance, SlideDirection)> RunEssentialBiBFS(int maxTotalStates)
            {
                if (verifiedGoalBoard == null || m > 25) return null;
                int emptyCnt = 0;
                for (int c = 0; c < m; c++) if (startBoard[c] == -1) emptyCnt++;
                if (emptyCnt != 1) return null;
                for (int c = 1; c < m; c++) if (dist[0, c] >= 99) return null;

                EvaluateBoard(verifiedGoalBoard, out _, out _);
                var isEss = new bool[m];
                byte nonEssCls = 255;
                int essCnt = 0;
                for (int c = 0; c < m; c++)
                {
                    int gTid = verifiedGoalBoard[c];
                    if (gTid >= 0)
                    {
                        int allIdx = movableToAllIdx[gTid];
                        if (tilePowered[allIdx] || Mathf.Abs(angularSpeed[allIdx]) > 0.01f ||
                            targetedTiles.Contains(allIdx) || allTiles[allIdx].PegCount > 0 ||
                            allTiles[allIdx].HasChime || !string.IsNullOrEmpty(allTiles[allIdx].Data?.Name))
                        {
                            isEss[c] = true;
                            essCnt++;
                        }
                        else
                        {
                            byte cls = tileClass[gTid];
                            if (nonEssCls == 255) nonEssCls = cls;
                            else if (nonEssCls != cls) return null;
                        }
                    }
                }
                if (essCnt == 0 || essCnt >= m - 1 || nonEssCls == 255) return null;

                sbyte sampleNonEssTid = -1;
                for (int c = 0; c < m; c++)
                    if (!isEss[c] && verifiedGoalBoard[c] >= 0) { sampleNonEssTid = verifiedGoalBoard[c]; break; }
                if (sampleNonEssTid < 0) return null;

                var fStates = new List<sbyte[]> { (sbyte[])startBoard.Clone() };
                var fPar = new List<int> { -1 };
                var fPushSlot = new List<int> { -1 };
                var fDir = new List<SlideDirection> { SlideDirection.Left };
                var fMap = new Dictionary<ulong, int>();
                ulong hStart = HashBoard(startBoard);
                fMap[hStart] = 0;

                var bStates = new List<sbyte[]>();
                var bPar = new List<int>();
                var bFwdPushSlot = new List<int>();
                var bFwdDir = new List<SlideDirection>();
                var bMap = new Dictionary<ulong, int>();

                int meetF = -1, meetB = -1;
                for (int ec = 0; ec < m; ec++)
                {
                    if (isEss[ec]) continue;
                    var gb = new sbyte[m];
                    for (int c = 0; c < m; c++)
                    {
                        if (isEss[c]) gb[c] = verifiedGoalBoard[c];
                        else if (c == ec) gb[c] = -1;
                        else gb[c] = sampleNonEssTid;
                    }
                    ulong gh = HashBoard(gb);
                    if (bMap.ContainsKey(gh)) continue;
                    int bi = bStates.Count;
                    bStates.Add(gb); bPar.Add(-1); bFwdPushSlot.Add(-1); bFwdDir.Add(SlideDirection.Left);
                    bMap[gh] = bi;
                    if (gh == hStart) { meetF = 0; meetB = bi; break; }
                }

                int fHead = 0, bHead = 0;
                while (meetF < 0 && fHead < fStates.Count && bHead < bStates.Count && (fStates.Count + bStates.Count) < maxTotalStates)
                {
                    if (ct.IsCancellationRequested) return null;
                    if (fStates.Count - fHead <= bStates.Count - bHead)
                    {
                        var cb = fStates[fHead];
                        int curI = fHead++;
                        for (int ec = 0; ec < m && meetF < 0; ec++)
                        {
                            if (cb[ec] != -1) continue;
                            foreach (var (dir, ray) in pushRays[ec])
                            {
                                for (int len = 1; len <= ray.Length; len++)
                                {
                                    int far = ray[len - 1];
                                    if (cb[far] < 0) break;
                                    var nb = (sbyte[])cb.Clone();
                                    nb[ec] = cb[ray[0]];
                                    for (int k = 1; k < len; k++) nb[ray[k - 1]] = cb[ray[k]];
                                    nb[far] = -1;
                                    ulong nh = HashBoard(nb);
                                    if (fMap.ContainsKey(nh)) continue;
                                    int ni = fStates.Count;
                                    fStates.Add(nb); fPar.Add(curI); fPushSlot.Add(far); fDir.Add(dir);
                                    fMap[nh] = ni;
                                    if (bMap.TryGetValue(nh, out int bi)) { meetF = ni; meetB = bi; break; }
                                }
                                if (meetF >= 0) break;
                            }
                        }
                    }
                    else
                    {
                        var cb = bStates[bHead];
                        int curI = bHead++;
                        for (int emptyS = 0; emptyS < m && meetF < 0; emptyS++)
                        {
                            if (cb[emptyS] != -1) continue;
                            foreach (var (dir, ray) in pullRays[emptyS])
                            {
                                for (int len = 1; len <= ray.Length; len++)
                                {
                                    int far = ray[len - 1];
                                    if (cb[far] < 0) break;
                                    var prevB = (sbyte[])cb.Clone();
                                    prevB[emptyS] = cb[ray[0]];
                                    for (int k = 1; k < len; k++) prevB[ray[k - 1]] = cb[ray[k]];
                                    prevB[far] = -1;
                                    ulong nh = HashBoard(prevB);
                                    if (bMap.ContainsKey(nh)) continue;
                                    int ni = bStates.Count;
                                    bStates.Add(prevB); bPar.Add(curI); bFwdPushSlot.Add(emptyS); bFwdDir.Add(dir);
                                    bMap[nh] = ni;
                                    if (fMap.TryGetValue(nh, out int fi)) { meetF = fi; meetB = ni; break; }
                                }
                                if (meetF >= 0) break;
                            }
                        }
                    }
                }

                if (meetF < 0) return null;
                var wb = (sbyte[])startBoard.Clone();
                var res = new List<(TileInstance, SlideDirection)>();
                void ApplyBiPush(int pushSlot, SlideDirection dir)
                {
                    sbyte pushedTid = wb[pushSlot];
                    res.Add((movableTiles[pushedTid], dir));
                    var chain = new List<int> { pushSlot };
                    int cur = pushSlot;
                    while (true)
                    {
                        int nxt = -1;
                        foreach (var o in outgoingAll[cur]) if (o.dir == dir) { nxt = o.dst; break; }
                        if (nxt < 0) break;
                        if (wb[nxt] == -1)
                        {
                            for (int k = chain.Count - 1; k >= 0; k--)
                            {
                                int fromS = chain[k];
                                int toS = (k == chain.Count - 1) ? nxt : chain[k + 1];
                                wb[toS] = wb[fromS];
                                wb[fromS] = -1;
                            }
                            break;
                        }
                        chain.Add(nxt);
                        cur = nxt;
                    }
                }

                var fwdChain = new List<int>();
                for (int cur = meetF; cur > 0; cur = fPar[cur]) fwdChain.Add(cur);
                fwdChain.Reverse();
                foreach (int step in fwdChain) ApplyBiPush(fPushSlot[step], fDir[step]);
                for (int cur = meetB; cur >= 0 && bPar[cur] >= 0; cur = bPar[cur]) ApplyBiPush(bFwdPushSlot[cur], bFwdDir[cur]);
                return EvaluateBoard(wb, out _, out _) ? res : null;
            }

            // Stage 1: Moves Challenge (<= MovesChallengeLimit multi-tile moves)
            if (snap.ScrambleMode == ScrambleKind.Moves)
            {
                var biSol = RunEssentialBiBFS(80000);
                if (biSol != null && biSol.Count <= MovesChallengeLimit) return biSol;
                var chSol = RunMultiTileAStar(0, 140000, MovesChallengeLimit);
                if (chSol != null) return chSol;
                chSol = RunMultiTileAStar(1, 160000, MovesChallengeLimit);
                if (chSol != null) return chSol;
                chSol = RunMultiTileAStar(2, 160000, MovesChallengeLimit);
                if (chSol != null) return chSol;
                if (biSol != null && (compFallbackSol == null || biSol.Count < compFallbackSol.Count))
                    compFallbackSol = biSol;
                if (compFallbackSol != null) return compFallbackSol;
            }

            // Stage 2: Low-weight multi-tile line-push A* & exact essential BiBFS (Gold-star move counts)
            List<(TileInstance, SlideDirection)> bestStage2 = null;
            if (m <= 25)
            {
                var biSol = RunEssentialBiBFS(160000);
                if (biSol != null) bestStage2 = biSol;
            }
            if (m <= 20)
            {
                var optSol = RunMultiTileAStar(1, 140000, 0);
                if (optSol != null && (bestStage2 == null || optSol.Count < bestStage2.Count)) bestStage2 = optSol;
                if (bestStage2 != null) return bestStage2;
            }
            if (bestStage2 != null) return bestStage2;
            if (m < 45)
            {
                var fastLow = RunMultiTileAStar(2, 140000, 0);
                if (fastLow != null) return fastLow;
                var fastMed = RunMultiTileAStar(4, 180000, 0);
                if (fastMed != null) return fastMed;
            }
            else
            {
                var hugeSol = RunMultiTileAStar(4, 220000, 0);
                if (hugeSol != null) return hugeSol;
            }
            if (compFallbackSol != null) return compFallbackSol;

            // Stage 3: Legacy single-tile weighted A* fallback
            int ComputeGoalDist(sbyte[] b) => ComputeGoalDist2(b).h;

            var states = new List<sbyte[]>();
            var parentIdx = new List<int>();
            var moveTileId = new List<int>();
            var moveDir = new List<SlideDirection>();
            var gCost = new List<int>();
            var visited = new HashSet<ulong>();
            var heap = new List<(int prio, int idx)>();

            void HeapPush(int prio, int idx)
            {
                heap.Add((prio, idx));
                int i = heap.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (heap[p].prio <= heap[i].prio) break;
                    (heap[p], heap[i]) = (heap[i], heap[p]);
                    i = p;
                }
            }

            int HeapPop()
            {
                int res = heap[0].idx;
                int last = heap.Count - 1;
                heap[0] = heap[last];
                heap.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = (i << 1) + 1;
                    int r = l + 1;
                    if (l >= heap.Count) break;
                    int best = (r < heap.Count && heap[r].prio < heap[l].prio) ? r : l;
                    if (heap[i].prio <= heap[best].prio) break;
                    (heap[i], heap[best]) = (heap[best], heap[i]);
                    i = best;
                }
                return res;
            }

            bool hasGoal = goalClassSlots != null;
            int hWeight = m >= 28 ? 12 : 6;
            int h0 = hasGoal ? ComputeGoalDist(startBoard) : locH0;

            states.Add(startBoard);
            parentIdx.Add(-1);
            moveTileId.Add(-1);
            moveDir.Add(SlideDirection.Left);
            gCost.Add(0);
            visited.Add(HashBoard(startBoard));
            HeapPush(hasGoal ? (h0 * hWeight) : (h0 * 6 - score0 * 3), 0);

            const int MaxExpanded = 250000;
            int foundIdx = -1;

            while (heap.Count > 0 && states.Count < MaxExpanded)
            {
                if (ct.IsCancellationRequested) return null;
                int curIdx = HeapPop();
                sbyte[] curBoard = states[curIdx];
                int curG = gCost[curIdx];

                for (int emptyC = 0; emptyC < m; emptyC++)
                {
                    if (curBoard[emptyC] != -1) continue;

                    foreach (var (srcC, dir) in incomingMoves[emptyC])
                    {
                        int tid = curBoard[srcC];
                        if (tid < 0) continue;

                        sbyte[] nextBoard = (sbyte[])curBoard.Clone();
                        nextBoard[emptyC] = (sbyte)tid;
                        nextBoard[srcC] = -1;

                        ulong hsh = HashBoard(nextBoard);
                        if (!visited.Add(hsh)) continue;

                        int nIdx = states.Count;
                        int ng = curG + 1;
                        states.Add(nextBoard);
                        parentIdx.Add(curIdx);
                        moveTileId.Add(tid);
                        moveDir.Add(dir);
                        gCost.Add(ng);

                        if (EvaluateBoard(nextBoard, out int sc, out int locH))
                        {
                            foundIdx = nIdx;
                            break;
                        }

                        int prio = hasGoal
                            ? (ng + ComputeGoalDist(nextBoard) * hWeight)
                            : (ng + locH * 6 - sc * 3);
                        HeapPush(prio, nIdx);
                    }
                    if (foundIdx >= 0) break;
                }
                if (foundIdx >= 0) break;
            }

            if (foundIdx < 0) return null;

            var solution = new List<(TileInstance, SlideDirection)>();
            int trace = foundIdx;
            while (trace > 0)
            {
                solution.Add((movableTiles[moveTileId[trace]], moveDir[trace]));
                trace = parentIdx[trace];
            }
            solution.Reverse();
            return solution;
        }

        public bool TrySlideTile(TileInstance tile, SlideDirection? preferredDirection = null)
        {
            if (CurrentPuzzle == null || IsSolved || tile == null || !tile.IsMovable)
                return false;
            if (ClockHeld)
                return false;   // the puzzle is behind the iris
            if (_searchRunning)
                return false;   // the solver is thinking: the board stays as it copied it

            if (preferredDirection.HasValue && TryPushLine(tile.CurrentSlot, preferredDirection.Value))
                return true;

            // Otherwise search all 4 directions for an empty slot reachable by a valid slide chain
            foreach (SlideDirection dir in Enum.GetValues(typeof(SlideDirection)))
            {
                if (TryPushLine(tile.CurrentSlot, dir))
                    return true;
            }

            return false;
        }

        private bool TryPushLine(int startSlot, SlideDirection dir)
        {
            var chain = new List<int>();
            int cursor = startSlot;
            int slotCount = CurrentPuzzle.BoardSlots.Count;

            while (cursor >= 0 && cursor < slotCount)
            {
                var slot = CurrentPuzzle.BoardSlots[cursor];
                if (!CanSlideInDirection(slot, dir))
                    return false;

                int next = GetNeighbor(slot, dir);
                if (next < 0)
                    return false;

                // A wrapped row/ring (cubes, cylinders) that is completely full of movable tiles never reaches an
                // empty slot: stop once the walk comes back round or has visited every slot.
                if (next == startSlot || chain.Count >= slotCount)
                    return false;

                chain.Add(cursor);

                if (!_slotOccupants.ContainsKey(next))
                {
                    // Found empty slot at `next`! Shift the entire chain forward by 1.
                    for (int i = chain.Count - 1; i >= 0; i--)
                    {
                        int fromSlot = chain[i];
                        int toSlot = (i == chain.Count - 1) ? next : chain[i + 1];
                        var movingTile = _slotOccupants[fromSlot];
                        _slotOccupants.Remove(fromSlot);
                        _slotOccupants[toSlot] = movingTile;
                        movingTile.CurrentSlot = toSlot;

                        var targetSlot = CurrentPuzzle.BoardSlots[toSlot];
                        movingTile.SetTargetTransform(targetSlot.Position * tileScale, targetSlot.Rotation);
                    }

                    MoveCount++;
                    _lastMoveTime = Time.time;
                    OnMoveCountChanged?.Invoke(MoveCount);
                    PlayRandomClipAt(_slideClips, transform.TransformPoint(CurrentPuzzle.BoardSlots[next].Position * tileScale));

                    RecomputeSimulation(playConnectionSfx: true);
                    return true;
                }

                // Occupied: if it's fixed (not movable) or wraps back into a full closed loop, we cannot push through it.
                if (!_slotOccupants[next].IsMovable)
                    return false;
                if (chain.Contains(next) || chain.Count >= CurrentPuzzle.BoardSlots.Count)
                    return false;

                cursor = next;
            }

            return false;
        }

        private static bool CanSlideInDirection(BoardSlotData slot, SlideDirection dir)
        {
            return dir switch
            {
                SlideDirection.Left => slot.CanSlideLeft,
                SlideDirection.Right => slot.CanSlideRight,
                SlideDirection.Up => slot.CanSlideUp,
                SlideDirection.Down => slot.CanSlideDown,
                _ => false
            };
        }

        private static int GetNeighbor(BoardSlotData slot, SlideDirection dir)
        {
            return dir switch
            {
                SlideDirection.Left => slot.Left,
                SlideDirection.Right => slot.Right,
                SlideDirection.Up => slot.Up,
                SlideDirection.Down => slot.Down,
                _ => -1
            };
        }

        private void Play3DOneShotAt(AudioClip clip, Vector3 worldPos, float volume = 1f)
        {
            if (clip == null) return;
            AudioSource src = _sfxPool[_sfxPoolCursor];
            if (src == null)
            {
                var go = new GameObject($"Sfx3D_{_sfxPoolCursor}");
                go.transform.SetParent(transform, false);
                src = go.AddComponent<AudioSource>();
                src.spatialBlend = 1.0f;
                src.dopplerLevel = 0f;
                src.minDistance = 0.25f;
                src.maxDistance = 5.0f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                _sfxPool[_sfxPoolCursor] = src;
            }
            _sfxPoolCursor = (_sfxPoolCursor + 1) % _sfxPool.Length;
            src.transform.position = worldPos;
            src.PlayOneShot(clip, volume * FxVolume);
        }

        private void PlayRandomClipAt(AudioClip[] clips, Vector3 worldPos, float volume = 1f)
        {
            if (clips != null && clips.Length > 0)
            {
                var c = clips[UnityEngine.Random.Range(0, clips.Length)];
                Play3DOneShotAt(c, worldPos, volume);
            }
        }

        private void RecomputeSimulation(bool playConnectionSfx = false)
        {
            var prevPoweredPipes = new HashSet<TileInstance>();
            var prevPressurizedBalloons = new HashSet<TileInstance>();
            var prevPoweredGears = new HashSet<TileInstance>();
            if (playConnectionSfx)
            {
                foreach (var t in _allTiles)
                {
                    if (t.IsPowered) prevPoweredPipes.Add(t);
                    if (t.IsPressurized) prevPressurizedBalloons.Add(t);
                    if (t.HasGear && Mathf.Abs(t.CurrentAngularSpeed) > 0.01f) prevPoweredGears.Add(t);
                }
            }

            foreach (var t in _allTiles)
            {
                t.CurrentAngularSpeed = 0f;
                t.IsPowered = false;
                t.IsPressurized = false;
                t.SteamColor = 0;
                foreach (var node in t.PipeLayers)
                {
                    node.IsPowered = false;
                    node.SteamColor = 0;
                    node.ComponentLeaks = 0;
                }
            }

            // 1. Multi-layer BFS steam pipe propagation (respecting Layer and LAYERCONNECT)
            int[] oppositeDir = { 1, 0, 3, 2 }; // Left<->Right, Up<->Down
            var pipeQueue = new Queue<(TileInstance tile, PipeLayerNode node)>();
            foreach (var t in _allTiles)
            {
                foreach (var node in t.PipeLayers)
                {
                    if (node.IsSource)
                    {
                        node.IsPowered = true;
                        node.SteamColor = node.SourceColor;
                        pipeQueue.Enqueue((t, node));
                    }
                }
            }

            while (pipeQueue.Count > 0)
            {
                var (curTile, curNode) = pipeQueue.Dequeue();

                // Internal LAYERCONNECT on the same tile
                if (curNode.HasLayerConnect)
                {
                    foreach (var other in curTile.PipeLayers)
                    {
                        if (other == curNode || !other.HasLayerConnect) continue;
                        int nextColor = other.SteamColor | curNode.SteamColor;
                        if (!other.IsPowered || nextColor != other.SteamColor)
                        {
                            other.IsPowered = true;
                            other.SteamColor = nextColor;
                            pipeQueue.Enqueue((curTile, other));
                        }
                    }
                }

                if (curTile.CurrentSlot < 0 || curTile.CurrentSlot >= CurrentPuzzle.BoardSlots.Count)
                    continue;

                var slot = CurrentPuzzle.BoardSlots[curTile.CurrentSlot];
                int[] neighbors = { slot.Left, slot.Right, slot.Up, slot.Down };

                for (int d = 0; d < 4; d++)
                {
                    if (!curNode.Openings[d] || neighbors[d] < 0)
                        continue;
                    if (!_slotOccupants.TryGetValue(neighbors[d], out var neighbor) || !neighbor.HasPipe)
                        continue;

                    foreach (var nbNode in neighbor.PipeLayers)
                    {
                        if (nbNode.Layer != curNode.Layer || !nbNode.Openings[oppositeDir[d]])
                            continue;

                        int nextColor = nbNode.SteamColor | curNode.SteamColor;
                        if (!nbNode.IsPowered || nextColor != nbNode.SteamColor)
                        {
                            nbNode.IsPowered = true;
                            nbNode.SteamColor = nextColor;
                            pipeQueue.Enqueue((neighbor, nbNode));
                        }
                    }
                }
            }

            // 2. Compute leaks & per-component pressurization, and update persistent steam/fire emitters
            int leakCount = UpdateSteamLeaks();
            _lastLeakCount = leakCount;

            foreach (var t in _allTiles)
            {
                foreach (var node in t.PipeLayers)
                {
                    if (!node.IsPowered) continue;
                    t.IsPowered = true;
                    t.SteamColor |= node.SteamColor;
                    int req = node.RequiredColor > 0 ? node.RequiredColor : t.RequiredColor;
                    if (node.ComponentLeaks == 0 && (req <= 0 || node.SteamColor == req))
                        t.IsPressurized = true;
                }
            }

            // Propagate pressurization to separate balloon tiles linked via STEAMPOWER (e.g. Hoverpod / cylinder-pipes)
            foreach (var t in _allTiles)
            {
                if (t.HasBalloon && t.BalloonSteamPowerTile >= 0 && t.BalloonSteamPowerTile < _allTiles.Count)
                {
                    if (_allTiles[t.BalloonSteamPowerTile].IsPressurized)
                    {
                        t.IsPowered = true;
                        t.IsPressurized = true;
                    }
                }
            }

            // 3. BFS gear speed propagation from all engine tiles (STEAMPOWER requires pressurized component)
            var queue = new Queue<TileInstance>();
            var visited = new HashSet<TileInstance>();

            foreach (var t in _allTiles)
            {
                if (!t.IsEngine) continue;
                if (t.RequiresSteam)
                {
                    bool steamOk = false;
                    if (t.SteamPowerTile >= 0 && t.SteamPowerTile < _allTiles.Count)
                    {
                        steamOk = _allTiles[t.SteamPowerTile].IsPressurized;
                    }
                    else
                    {
                        steamOk = IsAdjacentPipePressurized(t.CurrentSlot);
                    }

                    if (!steamOk)
                        continue;
                    t.IsPowered = true;
                }

                t.CurrentAngularSpeed = t.EngineSpeed;
                queue.Enqueue(t);
                visited.Add(t);
            }

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current.CurrentSlot < 0 || current.CurrentSlot >= CurrentPuzzle.BoardSlots.Count)
                    continue;

                var slot = CurrentPuzzle.BoardSlots[current.CurrentSlot];
                int[] neighbors = { slot.Left, slot.Right, slot.Up, slot.Down };
                foreach (var curGl in current.GearLayers)
                {
                    int layer = curGl.Layer;
                    int curTeeth = curGl.Teeth;

                    foreach (int nIdx in neighbors)
                    {
                        if (nIdx < 0 || !_slotOccupants.TryGetValue(nIdx, out var neighbor))
                            continue;
                        if (!neighbor.HasGear || visited.Contains(neighbor))
                            continue;

                        GearLayerNode? matchGl = null;
                        foreach (var ngl in neighbor.GearLayers)
                        {
                            if (ngl.Layer == layer && GearLayerNode.CanMesh(curGl.SizeClass, ngl.SizeClass))
                            {
                                matchGl = ngl;
                                break;
                            }
                        }
                        if (!matchGl.HasValue)
                            continue;

                        int nbTeeth = matchGl.Value.Teeth;
                        int safeNbTeeth = nbTeeth == 0 ? 1 : nbTeeth;
                        float ratio = (float)curTeeth / safeNbTeeth;
                        neighbor.CurrentAngularSpeed = -current.CurrentAngularSpeed * ratio;

                        // Snap to nearest interlocking tooth in the gear's local plane (supports tilted/rotated 3D pyramid faces)
                        var neighborSlot = CurrentPuzzle.BoardSlots[nIdx];
                        Quaternion gearPlaneFrame = slot.Rotation * current.GearPlaneRotation;
                        Vector3 deltaLocal = Quaternion.Inverse(gearPlaneFrame) * (neighborSlot.Position - slot.Position);
                        float contactAngle = -Mathf.Atan2(deltaLocal.z, deltaLocal.x);
                        bool isInternalMesh = (curTeeth < 0) != (nbTeeth < 0);
                        float halfTooth = Mathf.PI / Mathf.Max(1, Mathf.Abs(safeNbTeeth));
                        float targetPhase = isInternalMesh
                            ? contactAngle + halfTooth - (current.GearPhaseRad - contactAngle) * ratio
                            : contactAngle + Mathf.PI + halfTooth - (current.GearPhaseRad - contactAngle) * ratio;
                        float toothPitch = (Mathf.PI * 2f) / Mathf.Max(1, Mathf.Abs(safeNbTeeth));
                        neighbor.GearPhaseRad = targetPhase + Mathf.Round((neighbor.GearPhaseRad - targetPhase) / toothPitch) * toothPitch;

                        visited.Add(neighbor);
                        queue.Enqueue(neighbor);
                    }
                }
            }

            // Ensure unpowered gears also snap to their slot's nearest tooth parity without wiping peg orientation
            foreach (var t in _allTiles)
            {
                if (t.HasGear && !visited.Contains(t) && _slotParity.TryGetValue(t.CurrentSlot, out int p))
                {
                    float baseParity = p == 1 ? Mathf.PI / Mathf.Max(1, Mathf.Abs(t.GearTeeth)) : 0f;
                    float toothPitch = (Mathf.PI * 2f) / Mathf.Max(1, Mathf.Abs(t.GearTeeth));
                    t.GearPhaseRad = baseParity + Mathf.Round((t.GearPhaseRad - baseParity) / toothPitch) * toothPitch;
                }
            }

            UpdateAmbientAudio(leakCount);

            if (playConnectionSfx)
            {
                Vector3? newGearPos = null;
                Vector3? newPipePos = null;
                Vector3? balloonInflatePos = null;
                Vector3? balloonDeflatePos = null;
                foreach (var t in _allTiles)
                {
                    if (t.HasGear && !t.IsEngine && Mathf.Abs(t.CurrentAngularSpeed) > 0.01f && !prevPoweredGears.Contains(t))
                        newGearPos ??= t.transform.position;
                    if (t.HasPipe && !t.IsSteamSource && t.IsPowered && !prevPoweredPipes.Contains(t))
                        newPipePos ??= t.transform.position;
                    bool hasBalloon = t.Data != null && t.Data.Gadgets.Exists(g => g.Type == "balloon");
                    if (hasBalloon && t.IsPressurized && !prevPressurizedBalloons.Contains(t))
                        balloonInflatePos ??= t.transform.position;
                    else if (hasBalloon && !t.IsPressurized && prevPressurizedBalloons.Contains(t))
                        balloonDeflatePos ??= t.transform.position;
                }
                if (newGearPos.HasValue) PlayRandomClipAt(_gearConnectClips, newGearPos.Value);
                if (newPipePos.HasValue) PlayRandomClipAt(_pipeConnectClips, newPipePos.Value);
                if (balloonInflatePos.HasValue) Play3DOneShotAt(_inflateClip, balloonInflatePos.Value);
                if (balloonDeflatePos.HasValue) Play3DOneShotAt(_deflateClip, balloonDeflatePos.Value);
            }

            CheckFinishConditions(leakCount);
        }

        private void UpdateAmbientAudio(int leakCount)
        {
            if (_gearLoopSource != null)
            {
                int spinning = 0;
                Vector3 centroid = Vector3.zero;
                foreach (var t in _allTiles)
                {
                    if (t.HasGear && Mathf.Abs(t.CurrentAngularSpeed) > 0.01f)
                    {
                        spinning++;
                        centroid += t.transform.position;
                    }
                }
                if (spinning > 0)
                    _gearLoopSource.transform.position = centroid / spinning;
                _gearLoopSource.volume = spinning > 0 ? Mathf.Clamp01(0.12f + spinning * 0.05f) * FxVolume : 0f;
            }
        }

        private void UpdateHammerStrikes()
        {
            if (CurrentPuzzle == null) return;

            foreach (var hammerTile in _allTiles)
            {
                if (!hammerTile.HasHammer || hammerTile.Hammers.Count == 0) continue;

                foreach (var hn in hammerTile.Hammers)
                {
                    TileInstance gearTile = null;
                    if (hn.PowerSourceSlot >= 0)
                    {
                        _slotOccupants.TryGetValue(hn.PowerSourceSlot, out gearTile);
                    }
                    else if (hammerTile.HasGear && hammerTile.HasAnyPegs)
                    {
                        gearTile = hammerTile;
                    }
                    else if (hammerTile.CurrentSlot >= 0 && hammerTile.CurrentSlot < CurrentPuzzle.BoardSlots.Count)
                    {
                        var slot = CurrentPuzzle.BoardSlots[hammerTile.CurrentSlot];
                        _nbScratch[0] = slot.Left;
                        _nbScratch[1] = slot.Right;
                        _nbScratch[2] = slot.Up;
                        _nbScratch[3] = slot.Down;
                        for (int k = 0; k < 4; k++)
                        {
                            int n = _nbScratch[k];
                            if (n >= 0 && _slotOccupants.TryGetValue(n, out var adj) && adj.HasGear && adj.HasAnyPegs)
                            {
                                gearTile = adj;
                                break;
                            }
                        }
                    }

                    if (gearTile == null || !gearTile.HasGear || !gearTile.HasAnyPegs || Mathf.Abs(gearTile.CurrentAngularSpeed) <= 0.001f)
                    {
                        hn.LastSourceTile = null;
                        continue;
                    }

                    // Begin cocking the hammer lever ~14° early as the leading edge of the 3D peg contacts the lever tail,
                    // tracking the peg smoothly until it slips off the lever tip at 0° and snaps the mallet onto the bell.
                    float lead = Mathf.Sign(gearTile.CurrentAngularSpeed) * (14f * Mathf.Deg2Rad);
                    bool firstTrack = hn.LastSourceTile != gearTile;
                    hn.LastSourceTile = gearTile;

                    bool struckThisFrame = false;
                    int pegCount = Mathf.Min(gearTile.PegPolarAnglesRad.Count, hn.LastRevIndex.Length);
                    for (int p = 0; p < pegCount; p++)
                    {
                        int revIdx = Mathf.FloorToInt((gearTile.GearPhaseRad + lead - (gearTile.PegPolarAnglesRad[p] - hn.PowerAngle)) / (Mathf.PI * 2f));
                        if (firstTrack)
                        {
                            hn.LastRevIndex[p] = revIdx;
                        }
                        else if (revIdx != hn.LastRevIndex[p])
                        {
                            hn.LastRevIndex[p] = revIdx;
                            struckThisFrame = true;
                        }
                    }

                    if (struckThisFrame)
                    {
                        TileInstance bellTile = FindBellForHammerNode(hammerTile, hn);
                        hammerTile.TriggerHammerStrike(() =>
                        {
                            if (bellTile == null)
                            {
                                Play3DOneShotAt(_noChimeClip, hammerTile.transform.position);
                                return;
                            }
                            _lastAnyBellStrikeTime = Time.time;
                            _bellStrikeTimes[bellTile] = Time.time;
                            AudioClip clip = ResolveChimeClip(bellTile.ChimeSoundId);
                            Play3DOneShotAt(clip, bellTile.transform.position);
                            OnChimeStruck?.Invoke(bellTile.ChimeSoundId);
                        }, gearTile.CurrentAngularSpeed);
                    }
                }
            }
        }

        private TileInstance FindBellForHammerNode(TileInstance hammerTile, HammerNode hn)
        {
            if (hn.DynamicChimeSlot >= 0)
            {
                if (_slotOccupants.TryGetValue(hn.DynamicChimeSlot, out var dynBell) && dynBell.HasChime)
                    return dynBell;
                return null;
            }

            if (hammerTile.HasChime)
                return hammerTile;

            if (hn.ChimeTile >= 0 && hn.ChimeTile < _allTiles.Count)
            {
                var target = _allTiles[hn.ChimeTile];
                if (target != null && target.HasChime && IsSameOrAdjacentSlot(hammerTile.CurrentSlot, target.CurrentSlot))
                    return target;
            }

            if (hammerTile.CurrentSlot >= 0 && hammerTile.CurrentSlot < CurrentPuzzle.BoardSlots.Count)
            {
                var hSlot = CurrentPuzzle.BoardSlots[hammerTile.CurrentSlot];
                int[] adjSlots = { hSlot.Left, hSlot.Right, hSlot.Up, hSlot.Down };
                foreach (int s in adjSlots)
                {
                    if (s >= 0 && _slotOccupants.TryGetValue(s, out var occ) && occ.HasChime)
                        return occ;
                }
            }
            return null;
        }

        private bool IsSameOrAdjacentSlot(int a, int b)
        {
            if (a == b) return true;
            if (a < 0 || a >= CurrentPuzzle.BoardSlots.Count) return false;
            var s = CurrentPuzzle.BoardSlots[a];
            return s.Left == b || s.Right == b || s.Up == b || s.Down == b;
        }

        private AudioClip ResolveChimeClip(int soundId)
        {
            if (CurrentPuzzle != null && soundId >= 0 && soundId < CurrentPuzzle.Sounds.Count)
            {
                string wavName = System.IO.Path.GetFileNameWithoutExtension(CurrentPuzzle.Sounds[soundId]);
                var assets = CogsAssetLibrary.Instance;
                var clip = assets != null ? assets.ResolveAudio(wavName) : null;
                if (clip != null) return clip;
            }
            if (_chimeClips != null && _chimeClips.Length > 0)
                return _chimeClips[Mathf.Abs(soundId) % _chimeClips.Length];
            return null;
        }

        private int UpdateSteamLeaks()
        {
            int leaks = 0;
            _lastFireLeakCount = 0;
            int[] oppositeDir = { 1, 0, 3, 2 };

            var visitedNodes = new HashSet<PipeLayerNode>();
            var compQ = new Queue<(TileInstance tile, PipeLayerNode node)>();
            var compMembers = new List<PipeLayerNode>();
            var desiredEmitters = new Dictionary<(TileInstance tile, int layer, int dir), (Vector3 pos, Vector3 dir, int color, bool isJet, float jetScale)>();

            foreach (var startTile in _allTiles)
            {
                foreach (var startNode in startTile.PipeLayers)
                {
                    if (!startNode.IsPowered || !visitedNodes.Add(startNode))
                        continue;

                    compMembers.Clear();
                    compQ.Clear();
                    compQ.Enqueue((startTile, startNode));
                    int compLeakCount = 0;

                    while (compQ.Count > 0)
                    {
                        var (t, node) = compQ.Dequeue();
                        compMembers.Add(node);

                        if (node.HasLayerConnect)
                        {
                            foreach (var other in t.PipeLayers)
                            {
                                if (other.IsPowered && other.HasLayerConnect && visitedNodes.Add(other))
                                    compQ.Enqueue((t, other));
                            }
                        }

                        if (t.CurrentSlot < 0 || t.CurrentSlot >= CurrentPuzzle.BoardSlots.Count)
                            continue;

                        var slot = CurrentPuzzle.BoardSlots[t.CurrentSlot];
                        int[] neighbors = { slot.Left, slot.Right, slot.Up, slot.Down };

                        for (int d = 0; d < 4; d++)
                        {
                            if (!node.Openings[d]) continue;

                            bool connected = false;
                            if (neighbors[d] >= 0 && _slotOccupants.TryGetValue(neighbors[d], out var nb) && nb.HasPipe)
                            {
                                foreach (var nbNode in nb.PipeLayers)
                                {
                                    if (nbNode.Layer == node.Layer && nbNode.Openings[oppositeDir[d]])
                                    {
                                        connected = true;
                                        if (nbNode.IsPowered && visitedNodes.Add(nbNode))
                                            compQ.Enqueue((nb, nbNode));
                                    }
                                }
                            }

                            if (!connected)
                            {
                                bool isExhaustJet = node.IsEmitFire && (neighbors[d] < 0 || node.OpeningPositions[d].sqrMagnitude > 0.30f);
                                bool isRocketEngine = isExhaustJet && t.Data.Gadgets.Exists(g =>
                                    !string.IsNullOrEmpty(g.MeshId) &&
                                    (g.MeshId.Equals("meshEngine", StringComparison.OrdinalIgnoreCase) ||
                                     g.MeshId.ToLowerInvariant().Contains("rocket")));
                                if (!isExhaustJet && !node.IgnoreLeaks)
                                {
                                    leaks++;
                                    compLeakCount++;
                                }
                                if (node.SteamColor == 8 || isExhaustJet)
                                    _lastFireLeakCount++;

                                Vector3 localPos = node.CenterOffset + node.OpeningPositions[d];
                                int emitColor = isExhaustJet && node.SteamColor == 0 ? 8 : node.SteamColor;
                                float jetScale = isRocketEngine ? 1.9f : 1.0f;
                                desiredEmitters[(t, node.Layer, d)] = (localPos, node.OpeningDirs[d], emitColor, isExhaustJet, jetScale);
                            }
                        }
                    }

                    foreach (var member in compMembers)
                        member.ComponentLeaks = compLeakCount;
                }
            }

            // Retire emitters that are no longer active (let existing particles fade out smoothly instead of popping)
            var toRemove = new List<(TileInstance tile, int layer, int dir)>();
            foreach (var kv in _emitterMap)
            {
                if (!desiredEmitters.TryGetValue(kv.Key, out var want) || want.color != kv.Value.color || want.isJet != kv.Value.isJet)
                {
                    if (kv.Value.go != null)
                    {
                        var ps = kv.Value.go.GetComponent<ParticleSystem>();
                        if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                        var src = kv.Value.go.GetComponent<AudioSource>();
                        if (src != null) src.Stop();
                        Destroy(kv.Value.go, 0.55f);
                    }
                    toRemove.Add(kv.Key);
                }
            }
            foreach (var k in toRemove)
                _emitterMap.Remove(k);

            // Spawn only newly opened emitters; existing emitters keep streaming without interruption!
            foreach (var kv in desiredEmitters)
            {
                if (!_emitterMap.ContainsKey(kv.Key))
                {
                    var w = kv.Value;
                    var go = SpawnSteamEmitterAt(kv.Key.tile.transform, w.pos, w.dir, w.color, w.isJet, w.jetScale);
                    _emitterMap[kv.Key] = (go, w.color, w.isJet);
                }
            }

            // Balance per-emitter loop volume when multiple nozzles/leaks are active
            if (_emitterMap.Count > 0)
            {
                float perEmitterVol = Mathf.Clamp(0.45f / Mathf.Sqrt(_emitterMap.Count), 0.14f, 0.42f);
                foreach (var kv in _emitterMap)
                {
                    if (kv.Value.go == null) continue;
                    var src = kv.Value.go.GetComponent<AudioSource>();
                    if (src != null) src.volume = perEmitterVol * FxVolume;
                }
            }
            return leaks;
        }

        private void CheckFinishConditions(int leakCount)
        {
            if (CurrentPuzzle.FinishConditions.Count == 0)
                return;

            bool allMet = true;
            int evaluated = 0;
            foreach (var fc in CurrentPuzzle.FinishConditions)
            {
                if (fc.Type.Equals("speed", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    if (fc.Tile < 0 || fc.Tile >= _allTiles.Count)
                    {
                        allMet = false;
                        break;
                    }
                    float spd = _allTiles[fc.Tile].CurrentAngularSpeed;
                    string cmp = fc.Comparison ?? "greaterThan";
                    bool pass = cmp.StartsWith("less", StringComparison.OrdinalIgnoreCase) ? (fc.TargetValue >= 0f ? Mathf.Abs(spd) < fc.TargetValue : spd < fc.TargetValue)
                              : cmp.StartsWith("equal", StringComparison.OrdinalIgnoreCase) ? Mathf.Abs(spd - fc.TargetValue) < 0.05f
                              : spd > fc.TargetValue;
                    if (!pass)
                    {
                        allMet = false;
                        break;
                    }
                }
                else if (fc.Type.Equals("location", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    int targetSlot = Mathf.RoundToInt(fc.TargetValue);
                    if (fc.Tile < 0 || fc.Tile >= _allTiles.Count || _allTiles[fc.Tile].CurrentSlot != targetSlot)
                    {
                        allMet = false;
                        break;
                    }
                }
                else if (fc.Type.Equals("tileName", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    int targetSlot = Mathf.RoundToInt(fc.TargetValue);
                    string expectedName = fc.Extra.TryGetValue("name", out string n) ? n : string.Empty;
                    if (!_slotOccupants.TryGetValue(targetSlot, out var occ) ||
                        !string.Equals(occ.Data.Name, expectedName, StringComparison.OrdinalIgnoreCase))
                    {
                        allMet = false;
                        break;
                    }
                }
                else if (fc.Type.Equals("powered", StringComparison.OrdinalIgnoreCase) ||
                         fc.Type.Equals("pressurized", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    if (fc.Tile < 0 || fc.Tile >= _allTiles.Count || !_allTiles[fc.Tile].IsPowered)
                    {
                        allMet = false;
                        break;
                    }
                    if (fc.Type.Equals("pressurized", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!_allTiles[fc.Tile].IsPressurized)
                        {
                            allMet = false;
                            break;
                        }
                    }
                }
                else if (fc.Type.Equals("leakCount", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    if (leakCount > fc.TargetValue)
                    {
                        allMet = false;
                        break;
                    }
                }
                else if (fc.Type.Equals("tune", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    if (!AreAllTuneConditionsCurrentlyMet())
                    {
                        allMet = false;
                        break;
                    }
                }
                else if (fc.Type.Equals("noTouch", StringComparison.OrdinalIgnoreCase))
                {
                    evaluated++;
                    float waitSec = fc.Extra.TryGetValue("TIME", out string msStr) && float.TryParse(msStr, out float ms)
                        ? ms / 1000f
                        : 0.25f;
                    if (Time.time - _lastMoveTime < waitSec)
                    {
                        allMet = false;
                        break;
                    }
                }
            }

            if (evaluated > 0 && allMet && !IsSolved)
            {
                IsSolved = true;
                if (_uiAudioSource != null)
                {
                    if (_jackTransform != null && _jackPopClip != null)
                        _uiAudioSource.PlayOneShot(_jackPopClip, FxVolume);
                    else if (solveClip != null)
                        _uiAudioSource.PlayOneShot(solveClip, FxVolume);
                }
                if (_hasRocket && _rocketIgniteClip != null)
                    Play3DOneShotAt(_rocketIgniteClip, transform.position, 0.9f);
                OnPuzzleSolved?.Invoke();
                Debug.Log($"[CogVR] Puzzle '{CurrentPuzzle.Name}' solved in {MoveCount} moves ({ElapsedTime:F1}s)!");
            }
        }

        private bool AreAllTuneConditionsCurrentlyMet()
        {
            var reqs = _cachedTuneReqs ?? (_cachedTuneReqs = BuildTuneRequirements());
            if (reqs.Count == 0) return true;

            var allHammers = _cachedAllHammers;

            var activePairs = new List<(TuneRequirement req, TileInstance gear, float powerAngle)>();

            foreach (var tr in reqs)
            {
                if (tr.ChimeTile < 0 || tr.ChimeTile >= _allTiles.Count)
                    return false;
                var bellTile = _allTiles[tr.ChimeTile];

                HammerNode liveHammer = null;
                if (tr.IsDynamicChime)
                {
                    liveHammer = allHammers.Find(h => h.DynamicChimeSlot >= 0 && h.DynamicChimeSlot == bellTile.CurrentSlot);
                }
                else
                {
                    liveHammer = allHammers.Find(h => h.ChimeTile == tr.ChimeTile);
                }

                if (tr.Count == 0)
                {
                    if (Time.time - _lastAnyBellStrikeTime < 2.0f)
                        return false;
                    if (liveHammer != null && _slotOccupants.TryGetValue(liveHammer.PowerSourceSlot, out var g0) &&
                        g0 != null && g0.HasGear && g0.HasAnyPegs && Mathf.Abs(g0.CurrentAngularSpeed) > 0.01f)
                        return false;
                    continue;
                }

                if (liveHammer == null || !_slotOccupants.TryGetValue(liveHammer.PowerSourceSlot, out var gearTile) ||
                    gearTile == null || !gearTile.HasGear || !gearTile.HasAnyPegs || Mathf.Abs(gearTile.CurrentAngularSpeed) <= 0.01f)
                    return false;

                // Ensure each required chime has physically rung at least once since the last tile move
                if (!_bellStrikeTimes.TryGetValue(bellTile, out float lastBellTime) ||
                    lastBellTime < _lastMoveTime - 0.05f ||
                    Time.time - lastBellTime > 4.5f)
                    return false;

                activePairs.Add((tr, gearTile, liveHammer.PowerAngle));
            }

            if (activePairs.Count == 0)
                return true;

            // Test candidate song reference offsets anchored on each peg strike of the first active bell
            var (tr0, gear0, pAng0) = activePairs[0];
            float omega0 = gear0.CurrentAngularSpeed;
            for (int p = 0; p < gear0.PegPolarAnglesRad.Count; p++)
            {
                float curPolar0 = gear0.PegPolarAnglesRad[p] - gear0.GearPhaseRad;
                float travel = omega0 > 0f ? (curPolar0 - pAng0) : (pAng0 - curPolar0);
                travel = Mathf.Repeat(travel, Mathf.PI * 2f);
                float strike0Ms = travel / Mathf.Abs(omega0) * 1000f;
                float baseSongMs = strike0Ms - tr0.FirstOffsetMs;
                float[] songOffsets = { 0f, -40f, 40f, -80f, 80f };

                foreach (float off in songOffsets)
                {
                    float candidateSongMs = baseSongMs + off;
                    bool allHarmonyOk = true;
                    for (int i = 0; i < activePairs.Count; i++)
                    {
                        var (tri, geari, pAngi) = activePairs[i];
                        if (!DoesGearPhaseMatchTune(geari, geari.CurrentAngularSpeed, geari.GearPhaseRad, pAngi, candidateSongMs, tri))
                        {
                            allHarmonyOk = false;
                            break;
                        }
                    }
                    if (allHarmonyOk)
                        return true;
                }
            }
            return false;
        }

        private bool IsAdjacentPipePressurized(int slotIndex)
        {
            if (CurrentPuzzle == null || slotIndex < 0 || slotIndex >= CurrentPuzzle.BoardSlots.Count)
                return false;
            var slot = CurrentPuzzle.BoardSlots[slotIndex];
            int[] nb = { slot.Left, slot.Right, slot.Up, slot.Down };
            foreach (int n in nb)
            {
                if (n >= 0 && _slotOccupants.TryGetValue(n, out var occ) && occ.IsPressurized)
                    return true;
            }
            return false;
        }

        private GameObject SpawnSteamEmitterAt(Transform parent, Vector3 localPos, Vector3 localDir, int steamColor = 0, bool isJet = false, float jetScale = 1f)
        {
            var steamGo = new GameObject("SteamEmitter");
            steamGo.transform.SetParent(parent, false);
            Vector3 dir = localDir.sqrMagnitude > 0.001f ? localDir.normalized : Vector3.forward;
            bool isFire = steamColor == 8 || isJet;
            Vector3 spawnPos = localPos * tileScale;
            if (isFire)
                spawnPos += dir * (isJet ? 0.008f : 0.012f);
            steamGo.transform.localPosition = spawnPos;
            steamGo.transform.localRotation = Quaternion.LookRotation(dir, Vector3.up);

            // particle-fire.png already contains white/yellow/orange flame colors on a black RGB background
            // intended for additive blending, so keep its base tint pure white to preserve yellow/white highlights.
            Color tint = steamColor switch
            {
                1 => new Color(1.0f, 0.30f, 0.25f, 0.70f), // Red
                2 => new Color(1.0f, 0.88f, 0.25f, 0.70f), // Yellow
                3 => new Color(1.0f, 0.55f, 0.15f, 0.70f), // Orange (Red + Yellow)
                4 => new Color(0.30f, 0.60f, 1.00f, 0.70f), // Blue
                5 => new Color(0.75f, 0.35f, 0.95f, 0.70f), // Purple (Red + Blue)
                6 => new Color(0.30f, 0.92f, 0.40f, 0.70f), // Green (Yellow + Blue)
                7 => new Color(0.40f, 0.32f, 0.28f, 0.70f), // Brown (Red + Yellow + Blue)
                8 => Color.white,                          // Flame (additive sprite)
                _ => isFire ? Color.white : new Color(0.95f, 0.95f, 0.95f, 0.55f)
            };

            var ps = steamGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = isFire ? (isJet ? 0.45f * Mathf.Lerp(1f, jetScale, 0.35f) : 0.30f) : 0.55f;
            main.startSpeed = isFire ? (isJet ? 0.52f * Mathf.Lerp(1f, jetScale, 0.55f) : 0.24f) : 0.18f;
            main.startSize = isFire ? (isJet ? 0.095f * jetScale : 0.036f) : 0.045f;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = tint;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;

            var emission = ps.emission;
            emission.rateOverTime = isFire ? (isJet ? 50f * Mathf.Lerp(1f, jetScale, 0.45f) : 34f) : 24f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = isFire ? (isJet ? 7f : 6f) : 12f;
            shape.radius = isFire ? (isJet ? 0.004f * jetScale : 0.003f) : 0.012f;

            if (isFire)
            {
                var colOverLife = ps.colorOverLifetime;
                colOverLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(new Color(1.0f, 0.88f, 0.60f), 0.50f),
                        new GradientColorKey(new Color(0.95f, 0.38f, 0.10f), 1f)
                    },
                    new[]
                    {
                        new GradientAlphaKey(0.90f, 0f),
                        new GradientAlphaKey(0.75f, 0.45f),
                        new GradientAlphaKey(0f, 1f)
                    });
                colOverLife.color = grad;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                var sizeCurve = new AnimationCurve(
                    new Keyframe(0f, 0.55f),
                    new Keyframe(0.35f, 1.0f),
                    new Keyframe(1f, 0.35f));
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);
            }

            string particleTexName = isFire ? "particle-fire" : "steam";
            string particleTexPath = isFire ? "CogsImported/Textures/particle-fire" : "CogsImported/Textures/steam";
            var psr = steamGo.GetComponent<ParticleSystemRenderer>();
            var assets = CogsAssetLibrary.Instance;
            Texture2D steamTex = (assets != null ? assets.FindTexture(particleTexName) : null)
                              ?? Resources.Load<Texture2D>(particleTexPath);
            if (assets != null && assets.SteamParticleMaterial != null)
            {
                var mat = new Material(assets.SteamParticleMaterial);
                if (steamTex != null)
                {
                    mat.mainTexture = steamTex;
                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", steamTex);
                }
                mat.color = tint;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
                if (isFire)
                {
                    if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                    mat.SetInt("_ZWrite", 0);
                }
                psr.sharedMaterial = mat;
            }
            else
            {
                Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                if (particleShader != null)
                {
                    var mat = new Material(particleShader);
                    if (steamTex != null)
                    {
                        mat.mainTexture = steamTex;
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", steamTex);
                    }
                    Color baseCol = isFire ? Color.white : new Color(1f, 1f, 1f, 0.55f);
                    mat.color = baseCol;
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
                    if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                    if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", isFire ? 2f : 0f);
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)(isFire ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
                    mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = 3000;
                    psr.sharedMaterial = mat;
                }
            }

            // Attach a 3D point-source looping audio emitter directly at this steam/fire nozzle
            AudioClip loopClip = isFire
                ? _fireLoopClip
                : (_steamLoopClips != null && _steamLoopClips.Length > 0
                    ? _steamLoopClips[UnityEngine.Random.Range(0, _steamLoopClips.Length)]
                    : null);
            if (loopClip != null)
            {
                var emitSrc = steamGo.AddComponent<AudioSource>();
                emitSrc.clip = loopClip;
                emitSrc.loop = true;
                emitSrc.spatialBlend = 1.0f;
                emitSrc.dopplerLevel = 0f;
                emitSrc.minDistance = 0.15f;
                emitSrc.maxDistance = 3.5f;
                emitSrc.rolloffMode = AudioRolloffMode.Logarithmic;
                emitSrc.volume = 0.35f * FxVolume;
                emitSrc.time = UnityEngine.Random.Range(0f, loopClip.length);
                emitSrc.Play();
            }

            return steamGo;
        }

        public void ClearBoard()
        {
            foreach (var kv in _emitterMap)
            {
                if (kv.Value.go != null) Destroy(kv.Value.go);
            }
            _emitterMap.Clear();
            _splitGearParts.Clear();
            foreach (var sm in _scrollerMaterials)
            {
                if (sm != null) Destroy(sm);
            }
            _scrollerMaterials.Clear();
            foreach (var t in _allTiles)
            {
                if (t != null)
                    Destroy(t.gameObject);
            }
            _allTiles.Clear();
            _slotOccupants.Clear();
        }
    }
}
