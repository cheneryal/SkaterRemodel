using UnityEngine;
using HarmonyLib;
using System;
using System.IO;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;

namespace SkaterMod
{
    internal static class ModLogger
    {
        public static bool IsDebugMode = false;
        private static StreamWriter logWriter;
        private static readonly HashSet<string> loggedMessages = new HashSet<string>();

        static ModLogger()
        {
            try
            {
                string puckGamePath = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string logDirectory = Path.Combine(puckGamePath, "Logs");
                if (!Directory.Exists(logDirectory)) Directory.CreateDirectory(logDirectory);

                string logFilePath = Path.Combine(logDirectory, "SkaterMod.log");
                logWriter = new StreamWriter(logFilePath, false) { AutoFlush = true };
                Log("Logger initialized successfully.");
            }
            catch (Exception e)
            {
                Debug.LogError($"[SkaterMod] Failed to initialize file logger: {e.Message}");
                logWriter = null;
            }
        }

        public static void Log(string message)
        {
            Debug.Log($"[SkaterMod] {message}");
            logWriter?.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");
        }

        public static void LogOnce(string key, string message)
        {
            if (!loggedMessages.Contains(key))
            {
                loggedMessages.Add(key);
                Log(message);
            }
        }

        public static void Close()
        {
            logWriter?.Close();
            logWriter = null;
        }
    }

    internal class SkaterModMarker : MonoBehaviour
    {
        public PlayerTeam? LastAppliedTeam = null;
        public bool IsPreviewSkater = false;
        public bool MaterialsInstanced = false;
    }

    internal class ReparentedVanillaPart : MonoBehaviour { }

    /// <summary>
    /// Stores original vanilla textures on preserved head/helmet/leg-pad renderers
    /// so clearing a reskin restores vanilla cleanly.
    /// </summary>
    internal class OriginalVanillaTextureBackup : MonoBehaviour
    {
        public readonly Dictionary<Material, Texture> BaseMaps = new Dictionary<Material, Texture>();
        public readonly Dictionary<Material, Texture> MainTexs = new Dictionary<Material, Texture>();

        public void RecordIfNeeded(Material mat)
        {
            if (mat == null) return;
            if (!BaseMaps.ContainsKey(mat) && mat.HasProperty("_BaseMap"))
                BaseMaps[mat] = mat.GetTexture("_BaseMap");
            if (!MainTexs.ContainsKey(mat) && mat.HasProperty("_MainTex"))
                MainTexs[mat] = mat.GetTexture("_MainTex");
        }

        public void Restore(Material mat)
        {
            if (mat == null) return;
            if (BaseMaps.TryGetValue(mat, out Texture bm) && mat.HasProperty("_BaseMap"))
                mat.SetTexture("_BaseMap", bm);
            if (MainTexs.TryGetValue(mat, out Texture mt) && mat.HasProperty("_MainTex"))
                mat.SetTexture("_MainTex", mt);
        }
    }

    public class SkaterModPlugin : IPuckPlugin
    {
        private static readonly Harmony harmony = new Harmony("com.yourname.skatermod");

        public static AssetBundle SkaterPackBundle;
        public static GameObject SkaterPrefab;
        public static Shader GameShader;
        public static ModConfig Config;

        public bool OnEnable()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    ModLogger.Log("Dedicated server detected. Skipping SkaterMod loading.");
                    return true;
                }

                ModConfigManager.LoadConfig();
                Config = ModConfigManager.Config;

                string modPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string bundlePath = Path.Combine(modPath, "skaterpack");

                if (!File.Exists(bundlePath))
                {
                    string parentPath = Directory.GetParent(modPath)?.FullName;
                    if (!string.IsNullOrEmpty(parentPath))
                    {
                        string parentBundlePath = Path.Combine(parentPath, "skaterpack");
                        if (File.Exists(parentBundlePath)) bundlePath = parentBundlePath;
                    }
                }

                if (!File.Exists(bundlePath))
                {
                    ModLogger.Log($"ERROR: 'skaterpack' AssetBundle not found at {bundlePath}");
                    return false;
                }

                SkaterPackBundle = AssetBundle.LoadFromFile(bundlePath);
                if (SkaterPackBundle == null) return false;

                SkaterPrefab = SkaterPackBundle.LoadAsset<GameObject>("skater");
                if (SkaterPrefab == null)
                {
                    ModLogger.Log("ERROR: 'skater' prefab not found inside skaterpack AssetBundle.");
                    return false;
                }

                GameObject managerObject = new GameObject("SkaterModManager");
                managerObject.AddComponent<ModManager>();

                GameObject menuObject = new GameObject("SkaterModMenu");
                menuObject.AddComponent<SkaterModMenu>();

                harmony.PatchAll(typeof(SkaterModPlugin).Assembly);
                ModLogger.Log("SkaterMod Enabled and Patches Applied!");
            }
            catch (Exception e)
            {
                ModLogger.Log($"SkaterMod failed to load: {e}");
                return false;
            }
            return true;
        }

        public static void RefreshAllSkaterAppearances()
        {
            var allMarkers = UnityEngine.Object.FindObjectsByType<SkaterModMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var marker in allMarkers)
            {
                if (marker == null || marker.IsPreviewSkater) continue;
                marker.LastAppliedTeam = null;
                PlayerTeam teamToApply = PlayerTeam.Blue;

                Player player = marker.GetComponentInParent<Player>();
                LockerRoomPlayer menuPlayer = marker.GetComponentInParent<LockerRoomPlayer>();

                if (player != null)
                {
                    teamToApply = player.Team;
                }
                else if (menuPlayer != null)
                {
                    PlayerMesh pMesh = Traverse.Create(menuPlayer).Field<PlayerMesh>("playerMesh").Value;
                    if (pMesh != null)
                    {
                        var storage = pMesh.GetComponent<TeamStorage>();
                        if (storage != null) teamToApply = storage.CurrentTeam;
                    }
                }

                ModPlayerPatcher.ApplyTeamLook(marker, teamToApply);
            }
        }

        public static void RefreshLocalPlayerVisibility()
        {
            var visList = UnityEngine.Object.FindObjectsByType<LocalPlayerVisibility>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var vis in visList)
            {
                if (vis != null) vis.ApplyVisibilityNow();
            }
        }

        public bool OnDisable()
        {
            try
            {
                harmony.UnpatchSelf();
                if (SkaterPackBundle != null) SkaterPackBundle.Unload(true);
                ModLogger.Close();
            }
            catch (Exception e)
            {
                ModLogger.Log($"SkaterMod failed to unpatch: {e.Message}");
                return false;
            }
            return true;
        }
    }

    internal class TeamStorage : MonoBehaviour
    {
        public PlayerTeam CurrentTeam = PlayerTeam.Blue;
    }

    internal class VanillaMeshSuppressor : MonoBehaviour
    {
        private bool meshesNuked = false;

        public void HideRenderers()
        {
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.gameObject.name == "Username" || renderer.gameObject.name == "Number") continue;
                if (renderer.GetComponentInParent<PlayerHead>(true) != null) continue;
                if (renderer.GetComponentInParent<PlayerLegPad>(true) != null || renderer.gameObject.name.Contains("Leg Pad")) continue;

                renderer.enabled = false;
                renderer.forceRenderingOff = true;

                if (!meshesNuked)
                {
                    if (renderer is SkinnedMeshRenderer smr) smr.sharedMesh = null;
                    else if (renderer is MeshRenderer)
                    {
                        var mf = renderer.GetComponent<MeshFilter>();
                        if (mf != null) mf.sharedMesh = null;
                    }
                }
            }
            meshesNuked = true;
        }

        void LateUpdate() => HideRenderers();
    }

    [HarmonyPatch(typeof(PlayerBody), "OnNetworkPostSpawn")]
    internal class PlayerBody_Spawn_Patch
    {
        private static readonly HashSet<PlayerBody> patchedInstances = new HashSet<PlayerBody>();

        [HarmonyPostfix]
        static void Postfix(PlayerBody __instance)
        {
            if (patchedInstances.Contains(__instance)) return;

            try
            {
                Player player = __instance.Player;
                if (player == null) return;

                patchedInstances.Add(__instance);

                Transform originalPlayerMeshTransform = __instance.transform.Find("Player Mesh") ?? __instance.PlayerMesh?.transform;
                if (originalPlayerMeshTransform == null) return;

                Transform playerHeadTransform = DisableVanillaRenderers(originalPlayerMeshTransform, true);
                if (playerHeadTransform == null) return;

                foreach (Renderer r in playerHeadTransform.GetComponentsInChildren<Renderer>(true)) r.enabled = true;

                GameObject newSkater = GameObject.Instantiate(SkaterModPlugin.SkaterPrefab, __instance.transform);
                var marker = newSkater.AddComponent<SkaterModMarker>();
                newSkater.AddComponent<ChestLogoController>();

                Renderer headRenderer = FindHeadRenderer(playerHeadTransform);
                if (headRenderer != null)
                {
                    newSkater.AddComponent<SkinToneSync>().Initialize(marker, headRenderer);
                }

                newSkater.AddComponent<SkaterAnimationBridge>().Initialize(player, __instance, __instance.GetComponent<Movement>());
                newSkater.AddComponent<SkaterIKBridge>().Initialize(player, __instance);

                Transform newHeadBone = FindChildRecursive(newSkater.transform, "mixamorig:Head");
                if (newHeadBone != null)
                {
                    playerHeadTransform.SetParent(newHeadBone, false);
                    playerHeadTransform.localPosition = Vector3.zero;
                    playerHeadTransform.localRotation = Quaternion.identity;
                    playerHeadTransform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
                    playerHeadTransform.gameObject.SetActive(true);
                }

                string displayName = PlayerUtils.GetDisplayJerseyName(player) ?? player.Username ?? string.Empty;
                AttachAndConformBackPlates(newSkater, originalPlayerMeshTransform, displayName);

                ModPlayerPatcher.ApplyTeamLook(marker, player.Team);

                if (player.IsLocalPlayer)
                {
                    newSkater.AddComponent<LocalPlayerVisibility>().InitializeAndApply();
                }

                __instance.StartCoroutine(DelayedRoleBasedPatch(player, originalPlayerMeshTransform, newSkater));
            }
            catch (Exception e)
            {
                ModLogger.Log($"Critical error in PlayerBody_Spawn_Patch: {e}");
            }
        }

        public static Renderer FindHeadRenderer(Transform playerHeadTransform)
        {
            foreach (var r in playerHeadTransform.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) return r;
            }
            return playerHeadTransform.GetComponentInChildren<Renderer>(true);
        }

        private static IEnumerator DelayedRoleBasedPatch(Player player, Transform originalPlayerMeshTransform, GameObject newSkater)
        {
            yield return new WaitForSeconds(0.1f);

            Transform legPads = FindChildRecursive(originalPlayerMeshTransform, "Leg Pads");
            if (legPads == null) yield break;

            if (player.Role == PlayerRole.Goalie)
            {
                if (legPads.GetComponent<ReparentedVanillaPart>() == null)
                    legPads.gameObject.AddComponent<ReparentedVanillaPart>();
                SetHierarchyActiveAndVisible(legPads);

                var marker = newSkater != null ? newSkater.GetComponent<SkaterModMarker>() : null;
                if (marker != null)
                {
                    TeamAppearanceConfig appearance = (player.Team == PlayerTeam.Blue)
                        ? SkaterModPlugin.Config.BlueTeam
                        : SkaterModPlugin.Config.RedTeam;
                    ModPlayerPatcher.ApplyVanillaReskinOverrides(marker, appearance);
                }
            }
            else
            {
                legPads.gameObject.SetActive(false);
            }
        }

        public static void SetHierarchyActiveAndVisible(Transform parent)
        {
            if (parent == null) return;
            parent.gameObject.SetActive(true);
            foreach (Renderer r in parent.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
        }

        public static Transform FindChildRecursive(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child;
                Transform result = FindChildRecursive(child, name);
                if (result != null) return result;
            }
            return null;
        }

        public static Transform DisableVanillaRenderers(Transform originalPlayerMeshTransform, bool isGoalie)
        {
            var playerMeshComponent = originalPlayerMeshTransform.GetComponent<PlayerMesh>();
            if (playerMeshComponent == null || playerMeshComponent.PlayerHead == null) return null;

            if (SkaterModPlugin.GameShader == null)
            {
                var renderer = originalPlayerMeshTransform.GetComponentInChildren<SkinnedMeshRenderer>();
                if (renderer != null && renderer.material != null)
                {
                    SkaterModPlugin.GameShader = renderer.material.shader;
                }
            }

            Transform headTransform = playerMeshComponent.PlayerHead.transform;
            if (originalPlayerMeshTransform.GetComponent<VanillaMeshSuppressor>() == null)
                originalPlayerMeshTransform.gameObject.AddComponent<VanillaMeshSuppressor>();

            return headTransform;
        }

        public static void AttachAndConformBackPlates(
            GameObject newSkater,
            Transform sourceRoot,
            string displayUsername = null)
        {
            if (newSkater == null || sourceRoot == null) return;

            Transform usernameTransform = FindChildRecursive(sourceRoot, "Username");
            Transform numberTransform = FindChildRecursive(sourceRoot, "Number");
            Transform newSpineBone = FindChildRecursive(newSkater.transform, "mixamorig:Spine2");

            if (newSpineBone == null) return;

            if (usernameTransform != null)
            {
                SetHierarchyActiveAndVisible(usernameTransform);
                usernameTransform.SetParent(newSpineBone, false);

                int baseLength = 8;
                Vector3 finalScale = new Vector3(0.95f, 0.44f, 1.0f);
                if (!string.IsNullOrEmpty(displayUsername) && displayUsername.Length > baseLength)
                {
                    finalScale.x *= ((float)baseLength / displayUsername.Length);
                }

                usernameTransform.localPosition = new Vector3(0.0f, 0.085f, 0.215f);
                usernameTransform.localRotation = Quaternion.Euler(-4.874f, 180f, 0f);
                usernameTransform.localScale = finalScale;
            }

            if (numberTransform != null)
            {
                SetHierarchyActiveAndVisible(numberTransform);
                numberTransform.SetParent(newSpineBone, false);
                numberTransform.localPosition = new Vector3(0.0f, -0.145f, 0.220f);
                numberTransform.localRotation = Quaternion.Euler(-4.874f, 180f, 0f);
                numberTransform.localScale = new Vector3(0.80f, 0.74f, 1.0f);
            }

            if (usernameTransform != null || numberTransform != null)
            {
                var conformer = newSkater.GetComponent<JerseyBackPlateConformer>()
                             ?? newSkater.AddComponent<JerseyBackPlateConformer>();
                conformer.Initialize(newSpineBone, usernameTransform, numberTransform);
            }
        }

// <summary>
        /// Safely clones the active local player's or locker room skater's Username & Number
        /// onto the 3D UI preview skater via an inactive parent (zero script callbacks)
        /// and conforms them directly onto the preview skater's back mesh.
        /// </summary>
        public static void CloneAndConformPreviewBackPlates(GameObject previewSkater)
        {
            if (previewSkater == null) return;

            Transform previewSpine2 = FindChildRecursive(previewSkater.transform, "mixamorig:Spine2");
            if (previewSpine2 == null) return;

            // Clear previous conformed plates & immediately destroy previous source clones
            var existingConformer = previewSkater.GetComponent<JerseyBackPlateConformer>();
            if (existingConformer != null) existingConformer.ClearPlates();

            DestroyImmediateChildIfPresent(previewSpine2, "Username");
            DestroyImmediateChildIfPresent(previewSpine2, "Number");

            Transform srcUser = null;
            Transform srcNum = null;
            string displayName = null;

            // 1. Prefer active in-game local player
            var players = UnityEngine.Object.FindObjectsByType<Player>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var p in players)
            {
                if (p == null || !p.IsLocalPlayer) continue;
                srcUser = FindNonPreviewChild(p.transform, "Username");
                srcNum = FindNonPreviewChild(p.transform, "Number");
                if (srcUser != null || srcNum != null)
                {
                    displayName = PlayerUtils.GetDisplayJerseyName(p) ?? p.Username;
                    break;
                }
            }

            // 2. Fallback to LockerRoomPlayer (main menu)
            if (srcUser == null && srcNum == null)
            {
                var lockerPlayers = UnityEngine.Object.FindObjectsByType<LockerRoomPlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var lp in lockerPlayers)
                {
                    if (lp == null) continue;
                    srcUser = FindNonPreviewChild(lp.transform, "Username");
                    srcNum = FindNonPreviewChild(lp.transform, "Number");
                    if (srcUser != null || srcNum != null) break;
                }
            }

            if (srcUser == null && srcNum == null) return;

            var previewSMR = previewSkater.GetComponentInChildren<SkinnedMeshRenderer>(true);
            int previewLayer = previewSMR != null ? previewSMR.gameObject.layer : previewSkater.layer;

            GameObject tempInactive = new GameObject("TempInactiveBackPlateClone");
            tempInactive.SetActive(false);

            Transform clonedUser = null;
            Transform clonedNum = null;

            try
            {
                if (srcUser != null)
                {
                    clonedUser = SafeClonePlate(srcUser, "Username", tempInactive.transform, previewSpine2, previewLayer);
                    if (clonedUser != null)
                    {
                        int baseLength = 8;
                        Vector3 finalScale = new Vector3(0.95f, 0.44f, 1.0f);
                        if (!string.IsNullOrEmpty(displayName) && displayName.Length > baseLength)
                        {
                            finalScale.x *= ((float)baseLength / displayName.Length);
                        }
                        clonedUser.localPosition = new Vector3(0.0f, 0.085f, 0.215f);
                        clonedUser.localRotation = Quaternion.Euler(-4.874f, 180f, 0f);
                        clonedUser.localScale = finalScale;
                    }
                }

                if (srcNum != null)
                {
                    clonedNum = SafeClonePlate(srcNum, "Number", tempInactive.transform, previewSpine2, previewLayer);
                    if (clonedNum != null)
                    {
                        clonedNum.localPosition = new Vector3(0.0f, -0.145f, 0.220f);
                        clonedNum.localRotation = Quaternion.Euler(-4.874f, 180f, 0f);
                        clonedNum.localScale = new Vector3(0.80f, 0.74f, 1.0f);
                    }
                }
            }
            catch (Exception e)
            {
                ModLogger.Log($"[SkaterPreviewStage] Failed to clone back plates: {e.Message}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempInactive);
            }

            if (clonedUser != null || clonedNum != null)
            {
                var conformer = existingConformer ?? previewSkater.AddComponent<JerseyBackPlateConformer>();
                conformer.Initialize(previewSpine2, clonedUser, clonedNum);
            }
        }

        private static Transform SafeClonePlate(
            Transform src,
            string cloneName,
            Transform inactiveHolder,
            Transform targetParent,
            int layer)
        {
            MeshFilter srcFilter = src.GetComponentInChildren<MeshFilter>(true);
            Renderer srcRend = src.GetComponentInChildren<Renderer>(true);
            if (srcFilter == null || srcFilter.sharedMesh == null || srcFilter.sharedMesh.vertexCount == 0 || srcRend == null)
                return null;

            GameObject clone = UnityEngine.Object.Instantiate(src.gameObject, inactiveHolder);
            clone.name = cloneName;

            // Strip all scripts (including TMP) so no runtime callbacks fire on the preview clone
            Component[] comps = clone.GetComponentsInChildren<Component>(true);
            for (int i = comps.Length - 1; i >= 0; i--)
            {
                Component c = comps[i];
                if (c == null) continue;
                if (c is Transform || c is MeshFilter || c is MeshRenderer) continue;
                UnityEngine.Object.DestroyImmediate(c);
            }

            // Copy live rendered mesh + instanced materials from source
            MeshFilter dstFilter = clone.GetComponentInChildren<MeshFilter>(true);
            Renderer dstRend = clone.GetComponentInChildren<Renderer>(true);
            if (dstFilter != null) dstFilter.sharedMesh = srcFilter.sharedMesh;

            if (dstRend != null)
            {
                Material[] srcMats = srcRend.sharedMaterials;
                Material[] matCopies = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    matCopies[i] = srcMats[i] != null ? new Material(srcMats[i]) : null;
                }
                dstRend.sharedMaterials = matCopies;

                if (srcRend.HasPropertyBlock())
                {
                    MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                    srcRend.GetPropertyBlock(mpb);
                    dstRend.SetPropertyBlock(mpb);
                }

                dstRend.enabled = true;
                dstRend.forceRenderingOff = true;
            }

            SetLayerRecursive(clone.transform, layer);
            clone.transform.SetParent(targetParent, false);
            clone.SetActive(true);
            return clone.transform;
        }

        private static void DestroyImmediateChildIfPresent(Transform parent, string childName)
        {
            Transform child = parent.Find(childName);
            if (child != null)
            {
                child.SetParent(null);
                UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
        }

        private static Transform FindNonPreviewChild(Transform root, string exactName)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != exactName) continue;
                var marker = t.GetComponentInParent<SkaterModMarker>(true);
                if (marker != null && marker.IsPreviewSkater) continue;
                return t;
            }
            return null;
        }

        private static void SetLayerRecursive(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayerRecursive(child, layer);
        }
    }

    internal static class ModPlayerPatcher
    {
        public static void ApplyTeamLook(SkaterModMarker marker, PlayerTeam team)
        {
            if (marker == null || marker.LastAppliedTeam == team) return;
            marker.LastAppliedTeam = team;

            TeamAppearanceConfig appearance = (team == PlayerTeam.Blue)
                ? SkaterModPlugin.Config.BlueTeam
                : SkaterModPlugin.Config.RedTeam;

            if (appearance == null) return;

            ApplyAppearanceDirect(marker, appearance);
            ApplyVanillaReskinOverrides(marker, appearance);

            var chestLogo = marker.GetComponent<ChestLogoController>();
            if (chestLogo != null) chestLogo.ApplyLogo(appearance);

            // Re-apply local player visibility rules so hidden first-person parts stay hidden
            var localVis = marker.GetComponent<LocalPlayerVisibility>();
            if (localVis != null) localVis.ApplyVisibilityNow();

            var sync = marker.GetComponent<SkinToneSync>();
            if (sync != null) sync.ForceRefresh();
        }

        public static void ApplyAppearanceDirect(SkaterModMarker marker, TeamAppearanceConfig appearance)
        {
            if (marker == null || appearance == null) return;

            bool needInstance = !marker.MaterialsInstanced;

            foreach (Renderer renderer in marker.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.GetComponentInParent<PlayerHead>(true) != null ||
                    renderer.GetComponentInParent<PreviewClonedHeadMarker>(true) != null ||
                    renderer.GetComponent<JerseyBackPlateMarker>() != null ||
                    renderer.gameObject.name == "Username" ||
                    renderer.gameObject.name == "Number") continue;

                Material[] mats = needInstance ? renderer.materials : renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mat = mats[i];
                    if (mat == null) continue;

                    if (mat.name.StartsWith(ChestLogoController.ChestMaterialName)) continue;

                    if (SkaterModPlugin.GameShader != null && mat.shader != SkaterModPlugin.GameShader)
                    {
                        mat.shader = SkaterModPlugin.GameShader;
                    }

                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", null);
                    if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);

                    if (mat.name.StartsWith("Mat_Skin")) continue;

                    ResolveFeatureMaterial(mat.name, appearance, out Color color, out float metallic, out float smoothness);

                    mat.color = color;
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                }
            }
            

            marker.MaterialsInstanced = true;
        }

        /// <summary>
        /// Optionally applies helmet / goalie-mask / leg-pad textures from a selected Toaster Reskin Pack
        /// onto the preserved vanilla head and goalie pad renderers. Restores vanilla if cleared.
        /// </summary>
        public static void ApplyVanillaReskinOverrides(SkaterModMarker marker, TeamAppearanceConfig appearance)
        {
            if (marker == null || appearance == null || marker.IsPreviewSkater) return;

            Transform searchRoot = marker.transform.parent != null ? marker.transform.parent : marker.transform;
            var backup = marker.GetComponent<OriginalVanillaTextureBackup>() ?? marker.gameObject.AddComponent<OriginalVanillaTextureBackup>();

            Texture2D helmetTex = !string.IsNullOrEmpty(appearance.HelmetTexturePath)
                ? ChestLogoController.GetOrLoadTexture(appearance.HelmetTexturePath) : null;
            Texture2D maskTex = !string.IsNullOrEmpty(appearance.GoalieMaskTexturePath)
                ? ChestLogoController.GetOrLoadTexture(appearance.GoalieMaskTexturePath) : null;
            Texture2D padTex = !string.IsNullOrEmpty(appearance.LegPadTexturePath)
                ? ChestLogoController.GetOrLoadTexture(appearance.LegPadTexturePath) : null;

            foreach (Renderer r in searchRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string rName = r.gameObject.name;

                if (r.GetComponentInParent<PlayerHead>(true) != null)
                {
                    bool isMask = rName.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isHelmet = !isMask && rName.IndexOf("Helmet", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (isMask) ApplyOrRestoreTexture(r, maskTex, backup);
                    else if (isHelmet) ApplyOrRestoreTexture(r, helmetTex, backup);
                }
                else if (r.GetComponentInParent<PlayerLegPad>(true) != null || rName.IndexOf("Leg Pad", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ApplyOrRestoreTexture(r, padTex, backup);
                }
            }
        }

        private static void ApplyOrRestoreTexture(Renderer r, Texture2D tex, OriginalVanillaTextureBackup backup)
        {
            foreach (Material mat in r.materials)
            {
                if (mat == null) continue;
                backup.RecordIfNeeded(mat);

                if (tex != null)
                {
                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                    if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
                }
                else
                {
                    backup.Restore(mat);
                }
            }
        }

        private static void ResolveFeatureMaterial(
            string matName,
            TeamAppearanceConfig cfg,
            out Color color,
            out float metallic,
            out float smoothness)
        {
            metallic = 0f;
            smoothness = 0.22f;

            if (matName.StartsWith("Mat_Jersey_Primary"))        { color = TeamAppearanceConfig.ParseHex(cfg.JerseyPrimary, Color.blue);   smoothness = 0.15f; }
            else if (matName.StartsWith("Mat_Jersey_Secondary")) { color = TeamAppearanceConfig.ParseHex(cfg.JerseySecondary, Color.white); smoothness = 0.15f; }
            else if (matName.StartsWith("Mat_Jersey_Trim"))      { color = TeamAppearanceConfig.ParseHex(cfg.JerseyTrim, Color.black);     smoothness = 0.18f; }
            else if (matName.StartsWith("Mat_Pants_Accent"))     { color = TeamAppearanceConfig.ParseHex(cfg.PantsAccent, Color.white);    smoothness = 0.28f; }
            else if (matName.StartsWith("Mat_Pants"))            { color = TeamAppearanceConfig.ParseHex(cfg.Pants, Color.black);          smoothness = 0.28f; }
            else if (matName.StartsWith("Mat_Socks_Stripe"))     { color = TeamAppearanceConfig.ParseHex(cfg.SocksStripe, Color.white);    smoothness = 0.12f; }
            else if (matName.StartsWith("Mat_Socks_Primary"))    { color = TeamAppearanceConfig.ParseHex(cfg.SocksPrimary, Color.blue);    smoothness = 0.12f; }
            else if (matName.StartsWith("Mat_Gloves_Accent"))    { color = TeamAppearanceConfig.ParseHex(cfg.GlovesAccent, Color.blue);    smoothness = 0.38f; }
            else if (matName.StartsWith("Mat_Gloves_Primary"))   { color = TeamAppearanceConfig.ParseHex(cfg.GlovesPrimary, Color.black);  smoothness = 0.38f; }
            else if (matName.StartsWith("Mat_Skate_Boot"))       { color = TeamAppearanceConfig.ParseHex(cfg.SkateBoot, Color.black);      metallic = 0.08f; smoothness = 0.55f; }
            else if (matName.StartsWith("Mat_Skate_Holder"))     { color = TeamAppearanceConfig.ParseHex(cfg.SkateHolder, Color.white);    smoothness = 0.60f; }
            else if (matName.StartsWith("Mat_Skate_Blade"))      { color = TeamAppearanceConfig.ParseHex(cfg.SkateBlade, Color.gray);      metallic = 0.88f; smoothness = 0.82f; }
            else                                                 { color = TeamAppearanceConfig.ParseHex(cfg.JerseyPrimary, Color.white);  }
        }
    }

    [HarmonyPatch(typeof(PlayerMesh), "SetJerseyID")]
    internal class PlayerMesh_SetJerseyID_Patch
    {
        [HarmonyPostfix]
        static void Postfix(PlayerMesh __instance, int jerseyID, PlayerTeam team)
        {
            try
            {
                var storage = __instance.gameObject.GetComponent<TeamStorage>() ?? __instance.gameObject.AddComponent<TeamStorage>();
                storage.CurrentTeam = team;

                SkaterModMarker marker = __instance.GetComponentInParent<Player>()?.GetComponentInChildren<SkaterModMarker>()
                                      ?? __instance.GetComponentInParent<LockerRoomPlayer>()?.GetComponentInChildren<SkaterModMarker>();

                if (marker != null) ModPlayerPatcher.ApplyTeamLook(marker, team);
            }
            catch (Exception e)
            {
                ModLogger.Log($"SetJerseyID patch failed: {e}");
            }
        }
    }

    [HarmonyPatch]
    internal class LockerRoom_Patch
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(LockerRoomPlayer), "Start")]
        static void PatchMenuPlayer(LockerRoomPlayer __instance)
        {
            if (__instance.GetComponentInChildren<SkaterModMarker>() != null) return;

            try
            {
                PlayerMesh pMesh = Traverse.Create(__instance).Field<PlayerMesh>("playerMesh").Value;
                if (pMesh == null) return;

                Transform originalPlayerMeshTransform = pMesh.transform;
                Transform playerHeadTransform = PlayerBody_Spawn_Patch.DisableVanillaRenderers(originalPlayerMeshTransform, true);
                if (playerHeadTransform == null) return;

                foreach (Renderer r in playerHeadTransform.GetComponentsInChildren<Renderer>(true)) r.enabled = true;

                GameObject newSkater = GameObject.Instantiate(SkaterModPlugin.SkaterPrefab, __instance.transform);
                var marker = newSkater.AddComponent<SkaterModMarker>();
                newSkater.AddComponent<ChestLogoController>();
                newSkater.AddComponent<MenuSkaterHelper>();

                Renderer headRenderer = PlayerBody_Spawn_Patch.FindHeadRenderer(playerHeadTransform);
                if (headRenderer != null)
                {
                    newSkater.AddComponent<SkinToneSync>().Initialize(marker, headRenderer);
                }

                Transform newHeadBone = PlayerBody_Spawn_Patch.FindChildRecursive(newSkater.transform, "mixamorig:Head");
                if (newHeadBone != null)
                {
                    playerHeadTransform.SetParent(newHeadBone, false);
                    playerHeadTransform.localPosition = Vector3.zero;
                    playerHeadTransform.localRotation = Quaternion.identity;
                    playerHeadTransform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
                    playerHeadTransform.gameObject.SetActive(true);
                }

                PlayerBody_Spawn_Patch.AttachAndConformBackPlates(newSkater, originalPlayerMeshTransform);

                Transform legPads = PlayerBody_Spawn_Patch.FindChildRecursive(originalPlayerMeshTransform, "Leg Pads");
                if (legPads != null) PlayerBody_Spawn_Patch.SetHierarchyActiveAndVisible(legPads);

                var storage = pMesh.gameObject.GetComponent<TeamStorage>();
                PlayerTeam teamToApply = storage != null ? storage.CurrentTeam : PlayerTeam.Blue;

                ModPlayerPatcher.ApplyTeamLook(marker, teamToApply);
            }
            catch (Exception e)
            {
                ModLogger.Log($"Critical error in LockerRoomPlayer_Patch: {e}");
            }
        }
    }
}