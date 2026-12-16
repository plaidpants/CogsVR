using CogVR.CogsData;
using TMPro;
using UnityEngine;

namespace CogVR.VR
{
    /// <summary>
    /// Builds the 3D Cogs steampunk HUD stand: brass post with meshing gears,
    /// ticking 3D clock face, and rolling digit counter drums for Time & Moves.
    /// </summary>
    public class SteampunkClockHud : MonoBehaviour
    {
        [SerializeField] private TMP_Text targetText;

        private Transform _clockHand;
        private Transform _postGearLarge;
        private Transform _postGearSmall;
        private readonly Transform[] _timeDigits = new Transform[4];
        private readonly Transform[] _moveDigits = new Transform[3];

        private bool _standBuilt;

        private void Start()
        {
            if (CogsAssetLibrary.Instance != null)
            {
                if (CogsAssetLibrary.Instance.HasImportedAssets)
                    BuildSteampunkStand();
                else
                    CogsAssetLibrary.Instance.OnAssetsLoaded += HandleAssetsLoaded;
            }
            else
            {
                BuildSteampunkStand();
            }
        }

        private void OnDestroy()
        {
            if (CogsAssetLibrary.Instance != null)
                CogsAssetLibrary.Instance.OnAssetsLoaded -= HandleAssetsLoaded;
        }

        private void HandleAssetsLoaded()
        {
            if (!_standBuilt)
                BuildSteampunkStand();
        }

        private void BuildSteampunkStand()
        {
            if (_standBuilt) return;
            _standBuilt = true;
            var lib = CogsAssetLibrary.Instance;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var brassMat = new Material(lit) { color = new Color(0.88f, 0.68f, 0.22f) };
            if (brassMat.HasProperty("_Metallic")) brassMat.SetFloat("_Metallic", 0.85f);
            if (brassMat.HasProperty("_Smoothness")) brassMat.SetFloat("_Smoothness", 0.65f);

            var standRoot = new GameObject("SteampunkHudStand");
            standRoot.transform.SetParent(transform, false);
            standRoot.transform.localPosition = new Vector3(-245f, 0f, -15f);

            // 1. Vertical Brass Post (mesh_174) + Meshing Gears
            var postMesh = (lib != null ? lib.FindMesh("mesh_174", "axis02Copper") : null)
                        ?? Resources.Load<Mesh>("CogsImported/Models/mesh_174")
                        ?? Resources.Load<Mesh>("CogsImported/Models/axis02Copper");
            if (postMesh != null)
            {
                var postGo = new GameObject("BrassPost");
                postGo.transform.SetParent(standRoot.transform, false);
                postGo.transform.localPosition = new Vector3(-40f, 0f, 0f);
                postGo.transform.localScale = new Vector3(18f, 220f, 18f);
                postGo.AddComponent<MeshFilter>().sharedMesh = postMesh;
                postGo.AddComponent<MeshRenderer>().sharedMaterial = brassMat;
            }

            var gearLargeMesh = (lib != null ? lib.FindMesh("gear39", "gear16a") : null)
                             ?? Resources.Load<Mesh>("CogsImported/Models/gear39")
                             ?? Resources.Load<Mesh>("CogsImported/Models/gear16a");
            if (gearLargeMesh != null)
            {
                var gGo = new GameObject("PostGearLarge");
                gGo.transform.SetParent(standRoot.transform, false);
                gGo.transform.localPosition = new Vector3(-40f, 95f, 12f);
                gGo.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                gGo.transform.localScale = Vector3.one * 38f;
                gGo.AddComponent<MeshFilter>().sharedMesh = gearLargeMesh;
                gGo.AddComponent<MeshRenderer>().sharedMaterial = brassMat;
                _postGearLarge = gGo.transform;
            }

            var gearSmallMesh = (lib != null ? lib.FindMesh("gear12", "gear03Dark") : null)
                             ?? Resources.Load<Mesh>("CogsImported/Models/gear12")
                             ?? Resources.Load<Mesh>("CogsImported/Models/gear03Dark");
            if (gearSmallMesh != null)
            {
                var gGo = new GameObject("PostGearSmall");
                gGo.transform.SetParent(standRoot.transform, false);
                gGo.transform.localPosition = new Vector3(-40f, 45f, 12f);
                gGo.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                gGo.transform.localScale = Vector3.one * 38f;
                gGo.AddComponent<MeshFilter>().sharedMesh = gearSmallMesh;
                gGo.AddComponent<MeshRenderer>().sharedMaterial = brassMat;
                _postGearSmall = gGo.transform;
            }

            // 2. 3D Clock Face + Ticking Hand
            var faceMesh = (lib != null ? lib.FindMesh("clockFace") : null) ?? Resources.Load<Mesh>("CogsImported/Models/clockFace");
            var handMesh = (lib != null ? lib.FindMesh("clockHand") : null) ?? Resources.Load<Mesh>("CogsImported/Models/clockHand");
            var faceTex = (lib != null ? lib.FindTexture("uiHudClockTime-ipad", "uiHudClockTime") : null) ?? Resources.Load<Texture2D>("CogsImported/Textures/uiHudClockTime-ipad");
            var handTex = (lib != null ? lib.FindTexture("clockHand-ipad", "clockHand") : null) ?? Resources.Load<Texture2D>("CogsImported/Textures/clockHand-ipad");

            if (faceMesh != null)
            {
                var clockRoot = new GameObject("SteampunkClock3D");
                clockRoot.transform.SetParent(standRoot.transform, false);
                clockRoot.transform.localPosition = new Vector3(15f, 95f, -5f);
                clockRoot.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                clockRoot.transform.localScale = Vector3.one * 85f;

                var faceGo = new GameObject("ClockFace");
                faceGo.transform.SetParent(clockRoot.transform, false);
                faceGo.AddComponent<MeshFilter>().sharedMesh = faceMesh;
                var faceMat = new Material(lit);
                if (faceTex != null)
                {
                    faceMat.mainTexture = faceTex;
                    if (faceMat.HasProperty("_BaseMap")) faceMat.SetTexture("_BaseMap", faceTex);
                }
                if (faceMat.HasProperty("_Smoothness")) faceMat.SetFloat("_Smoothness", 0.5f);
                faceGo.AddComponent<MeshRenderer>().sharedMaterial = faceMat;

                if (handMesh != null)
                {
                    var handGo = new GameObject("ClockHand");
                    handGo.transform.SetParent(clockRoot.transform, false);
                    handGo.transform.localPosition = new Vector3(0f, 0.08f, 0f);
                    handGo.AddComponent<MeshFilter>().sharedMesh = handMesh;
                    var handMat = new Material(lit) { color = new Color(0.25f, 0.22f, 0.20f) };
                    if (handTex != null)
                    {
                        handMat.mainTexture = handTex;
                        if (handMat.HasProperty("_BaseMap")) handMat.SetTexture("_BaseMap", handTex);
                    }
                    handGo.AddComponent<MeshRenderer>().sharedMaterial = handMat;
                    _clockHand = handGo.transform;
                }
            }

            // 3. Rolling Digit Counters (Time MM:SS & Moves 000) beside the clock
            var digitMesh = (lib != null ? lib.FindMesh("counterDigitPrefab") : null)
                         ?? Resources.Load<Mesh>("CogsImported/Models/counterDigitPrefab");
            var counterTex = (lib != null ? lib.FindTexture("counter", "counter-time-dial-ipad") : null)
                          ?? Resources.Load<Texture2D>("CogsImported/Textures/counter")
                          ?? Resources.Load<Texture2D>("CogsImported/Textures/counter-time-dial-ipad");

            if (digitMesh != null)
            {
                var counterMat = CreateTexturedMat(lit, counterTex);

                for (int i = 0; i < 4; i++)
                {
                    float xOff = (i < 2 ? i * 16f : i * 16f + 8f) - 18f;
                    _timeDigits[i] = SpawnDigitDrum(standRoot.transform, $"TimeDigit_{i}", new Vector3(xOff, -15f, -10f), digitMesh, counterMat);
                }

                for (int i = 0; i < 3; i++)
                {
                    float xOff = i * 16f - 10f;
                    _moveDigits[i] = SpawnDigitDrum(standRoot.transform, $"MoveDigit_{i}", new Vector3(xOff, -52f, -10f), digitMesh, counterMat);
                }
            }
        }

        private static Material CreateTexturedMat(Shader lit, Texture2D tex)
        {
            var mat = new Material(lit);
            if (tex != null)
            {
                mat.mainTexture = tex;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            }
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.35f);
            return mat;
        }

        private static Transform SpawnDigitDrum(Transform parent, string name, Vector3 localPos, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * 22f;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go.transform;
        }

        public void SetLevelTargets(LevelEntry entry, int bestMoves = -1, float bestTime = -1f)
        {
            if (entry == null) return;
            if (targetText != null)
            {
                if (bestMoves >= 0 && bestTime >= 0f)
                {
                    int bSec = Mathf.FloorToInt(bestTime);
                    targetText.text = $"Gold: {entry.MoveGold}m | {entry.TimeGold / 60:00}:{entry.TimeGold % 60:00}   •   Best: {bestMoves}m | {bSec / 60:00}:{bSec % 60:00}";
                }
                else
                {
                    targetText.text = $"Gold Target: {entry.MoveGold} moves  |  {entry.TimeGold / 60:00}:{entry.TimeGold % 60:00}";
                }
            }
        }

        public void UpdateClock(float elapsedSeconds, int moves)
        {
            if (_clockHand != null)
            {
                float deg = (elapsedSeconds % 60f) * 6f;
                _clockHand.localRotation = Quaternion.Euler(0f, deg, 0f);
            }

            if (_postGearLarge != null)
                _postGearLarge.Rotate(Vector3.up, Time.deltaTime * 18f, Space.Self);
            if (_postGearSmall != null)
                _postGearSmall.Rotate(Vector3.up, -Time.deltaTime * 54f, Space.Self);

            int totalSec = Mathf.FloorToInt(elapsedSeconds);
            int mins = (totalSec / 60) % 100;
            int secs = totalSec % 60;
            SetDigit(_timeDigits[0], mins / 10);
            SetDigit(_timeDigits[1], mins % 10);
            SetDigit(_timeDigits[2], secs / 10);
            SetDigit(_timeDigits[3], secs % 10);

            int clampedMoves = Mathf.Clamp(moves, 0, 999);
            SetDigit(_moveDigits[0], clampedMoves / 100);
            SetDigit(_moveDigits[1], (clampedMoves / 10) % 10);
            SetDigit(_moveDigits[2], clampedMoves % 10);
        }

        private static void SetDigit(Transform drum, int digit)
        {
            if (drum == null) return;
            Quaternion target = Quaternion.Euler(digit * 36f, 0f, 0f);
            drum.localRotation = Quaternion.Slerp(drum.localRotation, target, Time.deltaTime * 12f);
        }
    }
}
