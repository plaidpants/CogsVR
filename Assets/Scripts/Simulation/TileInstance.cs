using System.Collections.Generic;
using CogVR.CogsData;
using UnityEngine;

namespace CogVR.Simulation
{
    public class PipeLayerNode
    {
        public int Layer;
        public bool IsSource;
        public int SourceColor;
        public int RequiredColor;
        public bool IsEmitFire;
        public bool IgnoreLeaks;
        public bool HasLayerConnect;
        public Vector3 CenterOffset = new Vector3(0f, 0.45f, 0f);
        public readonly bool[] Openings = new bool[4];
        public readonly Vector3[] OpeningPositions = new Vector3[4];
        public readonly Vector3[] OpeningDirs = new Vector3[4];

        // Runtime simulation state
        public bool IsPowered;
        public int SteamColor;
        public int ComponentLeaks;
    }

    public struct GearLayerNode
    {
        public int Layer;
        public int Teeth;
        public int SizeClass; // 0 = 1to1/engine, +2 = 2to1, -2 = 1to2, +3 = 3to1, -3 = 1to3

        public static int ParseSizeClass(string gType)
        {
            if (string.IsNullOrEmpty(gType)) return 0;
            string l = gType.ToLowerInvariant();
            if (l == "2to1") return 2;
            if (l == "1to2") return -2;
            if (l == "3to1") return 3;
            if (l == "1to3") return -3;
            return 0;
        }

        public static bool CanMesh(int sizeA, int sizeB) => sizeA + sizeB == 0;
    }

    public class HammerNode
    {
        public int PowerSourceSlot = -1;
        public float PowerAngle = Mathf.PI * 0.5f;
        public int ChimeTile = -1;
        public int DynamicChimeSlot = -1;
        public Transform VisualTransform;
        public TileInstance LastSourceTile;
        public readonly int[] LastRevIndex = new int[8];
    }

    /// <summary>
    /// Runtime instance of a Cogs tile occupying a board slot (or -1 for static boundary).
    /// </summary>
    public class TileInstance : MonoBehaviour
    {
        public int CurrentSlot { get; set; }
        public bool IsMovable { get; set; }
        public TileData Data { get; private set; }

        public bool HasGear { get; private set; }
        public bool IsEngine { get; private set; }
        public bool RequiresSteam { get; private set; }
        public int SteamPowerTile { get; private set; } = -1;
        public float EngineSpeed { get; private set; }
        public int GearTeeth { get; private set; } = 8;
        public readonly Dictionary<int, int> LayerTeeth = new Dictionary<int, int>();
        public readonly List<GearLayerNode> GearLayers = new List<GearLayerNode>();
        public readonly bool[] Pegs = new bool[4]; // Raw 3D mesh pegs (scaleX=+1): A=pi (9:00), B=3pi/2 (6:00), C=0 (3:00), D=pi/2 (12:00)
        public readonly List<float> PegPolarAnglesRad = new List<float>(4);
        public bool HasAnyPegs { get; private set; }
        public int PegCount { get; private set; }
        public float CurrentAngularSpeed { get; set; }
        public float GearPhaseRad { get; set; }
        public Quaternion GearPlaneRotation { get; private set; } = Quaternion.identity;
        public Vector3 GearLocalOffset { get; private set; } = new Vector3(0f, 0.35f, 0f);

        public bool HasHammer { get; private set; }
        public bool HasChime { get; private set; }
        public int ChimeSoundId { get; private set; } = -1;
        public int HammerChimeTile { get; private set; } = -1;
        public int HammerDynamicSlot { get; private set; } = -1;
        public readonly List<HammerNode> Hammers = new List<HammerNode>();

        public bool HasBalloon { get; private set; }
        public int BalloonSteamPowerTile { get; private set; } = -1;
        public bool IsBalloonFullyInflated => _balloonParts.Count == 0 || !IsPressurized || _balloonInflation >= 0.99f;

        public bool HasPipe { get; private set; }
        public bool IsSteamSource { get; private set; }
        public bool IsEmitFire { get; private set; }
        public bool IgnoreLeaks { get; private set; }
        public bool IsPowered { get; set; }
        public bool IsPressurized { get; set; }
        public int SourceColor { get; private set; }
        public int RequiredColor { get; private set; }
        public int SteamColor { get; set; }
        public readonly List<PipeLayerNode> PipeLayers = new List<PipeLayerNode>();

        private readonly List<(Transform tf, Quaternion baseRot)> _spinningParts = new List<(Transform, Quaternion)>();
        private readonly List<(Transform tf, Quaternion baseRot, float swingSign)> _hammerParts = new List<(Transform, Quaternion, float)>();
        private readonly List<(Transform tf, Vector3 baseScale)> _balloonParts = new List<(Transform, Vector3)>();
        private float _balloonInflation;
        private float _hammerStrikeTimer;
        private float _hammerCamPushDuration = 0.15f;
        private float _hammerSnapDuration = 0.045f;
        private float _hammerStrikeDuration = 0.195f;
        private bool _hammerImpactFired;
        private System.Action _onHammerImpact;
        private Vector3 _targetLocalPos;
        private Quaternion _targetLocalRot;
        private bool _hasTarget;

        public void Initialize(TileData data, int slotIndex, bool isMovable)
        {
            Data = data;
            CurrentSlot = slotIndex;
            IsMovable = isMovable;

            foreach (var gadget in data.Gadgets)
            {
                if (gadget.Type == "gear")
                {
                    HasGear = true;
                    int teeth = gadget.GetInt("TEETH", 8);
                    GearTeeth = teeth;
                    LayerTeeth[gadget.Layer] = teeth;
                    GearLocalOffset = gadget.Translate;
                    string gType = gadget.GetString("TYPE");
                    GearLayers.Add(new GearLayerNode
                    {
                        Layer = gadget.Layer,
                        Teeth = teeth,
                        SizeClass = GearLayerNode.ParseSizeClass(gType)
                    });
                    if (gType.StartsWith("engine", System.StringComparison.OrdinalIgnoreCase)
                        || gadget.Params.ContainsKey("ENGINESPEED")
                        || gadget.Params.ContainsKey("STEAMPOWER"))
                    {
                        IsEngine = true;
                        RequiresSteam = gadget.Params.ContainsKey("STEAMPOWER");
                        if (RequiresSteam)
                            SteamPowerTile = gadget.GetInt("STEAMPOWER", -1);
                        EngineSpeed = gadget.GetFloat("ENGINESPEED", 1.5f);
                    }
                    string pegsParam = gadget.GetString("PEGS");
                    if (!string.IsNullOrEmpty(pegsParam))
                    {
                        string p = pegsParam.ToUpperInvariant();
                        Pegs[0] |= p.Contains("A");
                        Pegs[1] |= p.Contains("B");
                        Pegs[2] |= p.Contains("C");
                        Pegs[3] |= p.Contains("D");
                    }
                    else
                    {
                        string mName = (!string.IsNullOrEmpty(gadget.MeshId) ? gadget.MeshId : gadget.LibMesh) ?? "";
                        int pegIdx = mName.IndexOf("peg", System.StringComparison.OrdinalIgnoreCase);
                        if (pegIdx >= 0)
                        {
                            string suffix = mName.Substring(pegIdx).ToUpperInvariant();
                            Pegs[0] |= suffix.Contains("A");
                            Pegs[1] |= suffix.Contains("B");
                            Pegs[2] |= suffix.Contains("C");
                            Pegs[3] |= suffix.Contains("D");
                        }
                    }
                    HasAnyPegs = Pegs[0] || Pegs[1] || Pegs[2] || Pegs[3];
                    PegCount = (Pegs[0] ? 1 : 0) + (Pegs[1] ? 1 : 0) + (Pegs[2] ? 1 : 0) + (Pegs[3] ? 1 : 0);
                }
                else if (gadget.Type == "chime")
                {
                    HasChime = true;
                    ChimeSoundId = gadget.GetInt("SOUNDID", 0);
                }
                else if (gadget.Type == "hammer")
                {
                    HasHammer = true;
                    int ctIdx = gadget.Params.ContainsKey("CHIMETILE") ? gadget.GetInt("CHIMETILE", -1) : -1;
                    int dcSlot = gadget.Params.ContainsKey("DYNAMICCHIME") ? gadget.GetInt("DYNAMICCHIME", -1) : -1;
                    if (ctIdx >= 0) HammerChimeTile = ctIdx;
                    if (dcSlot >= 0) HammerDynamicSlot = dcSlot;
                    Hammers.Add(new HammerNode
                    {
                        PowerSourceSlot = gadget.GetInt("POWERSOURCE", -1),
                        PowerAngle = gadget.GetFloat("POWERANGLE", Mathf.PI * 0.5f),
                        ChimeTile = ctIdx,
                        DynamicChimeSlot = dcSlot
                    });
                }
                else if (gadget.Type == "balloon")
                {
                    HasBalloon = true;
                    if (gadget.Params.ContainsKey("STEAMPOWER"))
                        BalloonSteamPowerTile = gadget.GetInt("STEAMPOWER", -1);
                }
                else if (gadget.Type == "pipe" || gadget.Type == "gauge"
                      || gadget.Params.ContainsKey("OPENING_L") || gadget.Params.ContainsKey("OPENING_R")
                      || gadget.Params.ContainsKey("OPENING_U") || gadget.Params.ContainsKey("OPENING_D"))
                {
                    HasPipe = true;
                    var node = PipeLayers.Find(n => n.Layer == gadget.Layer);
                    if (node == null)
                    {
                        node = new PipeLayerNode { Layer = gadget.Layer, CenterOffset = gadget.Translate };
                        PipeLayers.Add(node);
                    }
                    else
                    {
                        node.CenterOffset = gadget.Translate;
                    }

                    int col = gadget.GetInt("COLOR", 0);
                    int matchCol = gadget.GetInt("MATCHCOLOR", 0);
                    if (gadget.GetString("SOURCE").Equals("true", System.StringComparison.OrdinalIgnoreCase))
                    {
                        IsSteamSource = true;
                        SourceColor = col;
                        node.IsSource = true;
                        node.SourceColor = col;
                    }
                    if (gadget.GetString("EMIT").Equals("fire", System.StringComparison.OrdinalIgnoreCase))
                    {
                        IsEmitFire = true;
                        node.IsEmitFire = true;
                    }
                    if (gadget.Params.ContainsKey("IGNORELEAKS"))
                    {
                        IgnoreLeaks = true;
                        node.IgnoreLeaks = true;
                    }
                    if (gadget.Params.ContainsKey("LAYERCONNECT"))
                        node.HasLayerConnect = true;
                    if (matchCol > 0)
                    {
                        RequiredColor = matchCol;
                        node.RequiredColor = matchCol;
                    }
                    TrySetOpening(node, gadget, "OPENING_L", 0, Vector3.left);
                    TrySetOpening(node, gadget, "OPENING_R", 1, Vector3.right);
                    TrySetOpening(node, gadget, "OPENING_U", 2, Vector3.forward);
                    TrySetOpening(node, gadget, "OPENING_D", 3, Vector3.back);
                }
            }
        }

        private static void TrySetOpening(PipeLayerNode node, GadgetData g, string key, int idx, Vector3 fallbackDir)
        {
            if (!g.Params.TryGetValue(key, out string raw)) return;
            node.Openings[idx] = true;
            var parts = raw.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 &&
                float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float px) &&
                float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float py) &&
                float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pz))
            {
                node.OpeningPositions[idx] = new Vector3(px, py, pz);
            }
            else
            {
                node.OpeningPositions[idx] = fallbackDir * 0.45f;
            }

            if (parts.Length >= 6 &&
                float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dx) &&
                float.TryParse(parts[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dy) &&
                float.TryParse(parts[5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dz))
            {
                Vector3 d = new Vector3(dx, dy, dz);
                node.OpeningDirs[idx] = d.sqrMagnitude > 0.0001f ? d.normalized : fallbackDir;
            }
            else
            {
                node.OpeningDirs[idx] = fallbackDir;
            }
        }

        public void RegisterSpinningPart(Transform part, Mesh gearMesh = null)
        {
            if (part != null)
            {
                // Non-pegged flat gears ignore decorative Y-only rotations for tooth phase-locking,
                // while pegged gears preserve authored Y rotation so 3D pegs match internal mechanics.
                Quaternion lr = part.localRotation;
                bool isYOnly = Mathf.Abs(lr.x) < 0.01f && Mathf.Abs(lr.z) < 0.01f;
                if (!isYOnly && GearPlaneRotation == Quaternion.identity)
                    GearPlaneRotation = lr;
                Quaternion spinBaseRot = (isYOnly && !HasAnyPegs) ? Quaternion.identity : lr;
                _spinningParts.Add((part, spinBaseRot));

                if (HasAnyPegs && PegPolarAnglesRad.Count == 0)
                {
                    Extract3DPegAnglesFromMesh(gearMesh, spinBaseRot);
                }
            }
        }

        private void Extract3DPegAnglesFromMesh(Mesh gearMesh, Quaternion spinBaseRot)
        {
            var localPegDirs = new List<Vector3>(4);
            if (gearMesh != null && gearMesh.isReadable)
            {
                Vector3[] verts = gearMesh.vertices;
                var clusterSums = new List<Vector2>(4);
                var clusterCounts = new List<int>(4);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    if (v.y <= 0.22f || (v.x * v.x + v.z * v.z) <= 0.02f)
                        continue;

                    Vector2 xz = new Vector2(v.x, v.z);
                    Vector2 dir = xz.normalized;
                    int matchIdx = -1;
                    for (int c = 0; c < clusterSums.Count; c++)
                    {
                        if (Vector2.Dot(clusterSums[c].normalized, dir) > 0.85f)
                        {
                            matchIdx = c;
                            break;
                        }
                    }
                    if (matchIdx >= 0)
                    {
                        clusterSums[matchIdx] += xz;
                        clusterCounts[matchIdx]++;
                    }
                    else
                    {
                        clusterSums.Add(xz);
                        clusterCounts.Add(1);
                    }
                }

                for (int c = 0; c < clusterSums.Count; c++)
                {
                    if (clusterCounts[c] >= 4)
                    {
                        Vector2 avg = clusterSums[c] / clusterCounts[c];
                        localPegDirs.Add(new Vector3(avg.x, 0f, avg.y));
                    }
                }
            }

            if (localPegDirs.Count == 0)
            {
                if (Pegs[0]) localPegDirs.Add(new Vector3(-0.30f, 0f, 0f));
                if (Pegs[1]) localPegDirs.Add(new Vector3(0f, 0f, -0.30f));
                if (Pegs[2]) localPegDirs.Add(new Vector3(0.30f, 0f, 0f));
                if (Pegs[3]) localPegDirs.Add(new Vector3(0f, 0f, 0.30f));
            }

            Quaternion invPlane = Quaternion.Inverse(GearPlaneRotation);
            foreach (var pLocal in localPegDirs)
            {
                Vector3 inPlane = invPlane * (spinBaseRot * pLocal);
                float polar = Mathf.Repeat(Mathf.Atan2(inPlane.z, inPlane.x), Mathf.PI * 2f);
                PegPolarAnglesRad.Add(polar);
            }
            PegPolarAnglesRad.Sort();
            HasAnyPegs = PegPolarAnglesRad.Count > 0;
            PegCount = PegPolarAnglesRad.Count;
        }

        public void RegisterHammerPart(Transform part, string meshName = "")
        {
            if (part != null)
            {
                float swingSign = (!string.IsNullOrEmpty(meshName) && meshName.ToLowerInvariant().Contains("right")) ? 1f : -1f;
                _hammerParts.Add((part, part.localRotation, swingSign));
            }
        }

        private const float DeflatedBalloonScale = 0.4f;

        public void RegisterBalloonPart(Transform part)
        {
            if (part != null)
            {
                _balloonParts.Add((part, part.localScale));
                part.localScale = part.localScale * DeflatedBalloonScale;   // round when deflated
            }
        }

        public void TriggerHammerStrike(System.Action onImpact = null, float gearAngularSpeed = 1.635f)
        {
            // Match cam-push duration to the exact 14° angular lead before PowerAngle so fast and slow gears
            // release at 0° and strike the bell with identical post-release timing (0 ms speed skew).
            _hammerCamPushDuration = Mathf.Clamp((14f * Mathf.Deg2Rad) / Mathf.Max(0.25f, Mathf.Abs(gearAngularSpeed)), 0.05f, 0.45f);
            _hammerSnapDuration = 0.045f;
            _hammerStrikeDuration = _hammerCamPushDuration + _hammerSnapDuration;
            _hammerStrikeTimer = _hammerStrikeDuration;
            _hammerImpactFired = false;
            _onHammerImpact = onImpact;
        }

        public void SetTargetTransform(Vector3 localPos, Quaternion localRot, bool immediate = false)
        {
            _targetLocalPos = localPos;
            _targetLocalRot = localRot;
            _hasTarget = true;
            if (immediate)
            {
                transform.localPosition = localPos;
                transform.localRotation = localRot;
            }
        }

        private void Update()
        {
            if (_hasTarget)
            {
                transform.localPosition = Vector3.Lerp(transform.localPosition, _targetLocalPos, Time.deltaTime * 16f);
                transform.localRotation = Quaternion.Slerp(transform.localRotation, _targetLocalRot, Time.deltaTime * 16f);
            }

            if (HasGear)
            {
                if (Mathf.Abs(CurrentAngularSpeed) > 0.001f && !PuzzleBoard.MachineFrozen)
                    GearPhaseRad += CurrentAngularSpeed * Time.deltaTime;

                // Positive angular speed spins clockwise (+phaseDeg around +Y), pushing the hammer lever tail away from the bell
                float phaseDeg = GearPhaseRad * Mathf.Rad2Deg;
                foreach (var (tf, baseRot) in _spinningParts)
                {
                    if (tf != null)
                        tf.localRotation = baseRot * Quaternion.AngleAxis(phaseDeg, Vector3.up);
                }
            }

            if (_hammerStrikeTimer > 0f)
            {
                _hammerStrikeTimer = Mathf.Max(0f, _hammerStrikeTimer - Time.deltaTime);
                float elapsed = _hammerStrikeDuration - _hammerStrikeTimer;
                if (elapsed >= _hammerCamPushDuration + _hammerSnapDuration * 0.85f && !_hammerImpactFired)
                {
                    _hammerImpactFired = true;
                    _onHammerImpact?.Invoke();
                    _onHammerImpact = null;
                }
                // Cam-push while the 3D peg rides up the lever tail (0..camPushDuration), then fast spring snap onto the bell
                float profile;
                if (elapsed < _hammerCamPushDuration)
                {
                    float u = elapsed / Mathf.Max(0.01f, _hammerCamPushDuration);
                    profile = Mathf.SmoothStep(0f, 1f, u);
                }
                else
                {
                    float u = Mathf.Clamp01((elapsed - _hammerCamPushDuration) / Mathf.Max(0.01f, _hammerSnapDuration));
                    profile = 1f - u * u;
                }
                float swingDeg = Mathf.Max(0f, profile) * 25f;
                foreach (var (tf, baseRot, swingSign) in _hammerParts)
                {
                    if (tf != null)
                        tf.localRotation = baseRot * Quaternion.AngleAxis(swingDeg * swingSign, Vector3.up);
                }
            }

            if (_balloonParts.Count > 0)
            {
                float target = IsPressurized ? 1f : 0f;
                _balloonInflation = Mathf.MoveTowards(_balloonInflation, target, Time.deltaTime * 2.2f);
                // Uniform size, so a deflated balloon is a small round one; it bulges a little
                // sideways on the way up.
                float sz = Mathf.Lerp(DeflatedBalloonScale, 1.0f, _balloonInflation);
                float sxy = sz + Mathf.Sin(_balloonInflation * Mathf.PI) * 0.08f;
                foreach (var (tf, baseScale) in _balloonParts)
                {
                    if (tf != null)
                        tf.localScale = Vector3.Scale(baseScale, new Vector3(sxy, sxy, sz));
                }
            }
        }
    }
}
