using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkaterMod
{
    internal class PreviewClonedHeadMarker : MonoBehaviour { }

    /// <summary>
    /// Isolated 3D RenderTexture turntable for live skater customization previews in the UI menu.
    /// Clones the active base-game PlayerHead safely via an inactive parent (zero script callbacks)
    /// and disables completely when the menu is closed so it uses zero GPU/CPU during gameplay.
    /// </summary>
    public class SkaterPreviewStage : MonoBehaviour
    {
        public const string ClonedHeadRootName = "PreviewClonedHead";

        public RenderTexture PreviewTexture { get; private set; }
        public bool AutoSpin { get; set; } = false;

        private Camera _camera;
        private Transform _turntable;
        private GameObject _previewSkater;
        private Animator _previewAnimator;
        private SkaterModMarker _marker;
        private ChestLogoController _chestLogo;

        private GameObject _clonedHeadRoot;
        private readonly List<Renderer> _clonedHelmetRenderers = new List<Renderer>();
        private readonly Dictionary<Material, Texture> _origHelmetBaseMaps = new Dictionary<Material, Texture>();
        private readonly Dictionary<Material, Texture> _origHelmetMainTexs = new Dictionary<Material, Texture>();
        private Color _previewNeckColor = new Color(183f / 255f, 143f / 255f, 112f / 255f);

        private float _currentYaw = 0f;
        private float _zoom01 = 0.0f;
        private bool _isActive = false;

        private static readonly Vector3 StageOrigin = new Vector3(0f, -500f, 0f);
        private static readonly Color DefaultSkinColor = new Color(183f / 255f, 143f / 255f, 112f / 255f);

        public void Initialize()
        {
            if (PreviewTexture != null) return;

            transform.position = StageOrigin;

            PreviewTexture = new RenderTexture(512, 680, 24, RenderTextureFormat.ARGB32)
            {
                name = "SkaterMod_PreviewRT",
                antiAliasing = 1
            };
            PreviewTexture.Create();

            GameObject pivotObj = new GameObject("PreviewTurntable");
            pivotObj.transform.SetParent(transform, false);
            pivotObj.transform.localPosition = Vector3.zero;
            _turntable = pivotObj.transform;

            GameObject camObj = new GameObject("PreviewCamera");
            camObj.transform.SetParent(transform, false);
            _camera = camObj.AddComponent<Camera>();
            _camera.targetTexture = PreviewTexture;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.11f, 0.125f, 0.16f, 1f);
            _camera.fieldOfView = 28f;
            _camera.nearClipPlane = 0.5f;
            _camera.farClipPlane = 10f;
            _camera.useOcclusionCulling = false;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.depth = -100;

            CreatePreviewLight("KeyLight", new Vector3(1.8f, 2.4f, 3.0f), new Color(1.0f, 0.99f, 0.97f), 9.5f, 10f);
            CreatePreviewLight("FillLight", new Vector3(-2.1f, 1.5f, 2.5f), new Color(0.86f, 0.92f, 1.0f), 6.5f, 10f);
            CreatePreviewLight("RimLight", new Vector3(0.0f, 2.2f, -2.6f), new Color(0.82f, 0.88f, 1.0f), 6.0f, 10f);

            SpawnPreviewSkater();
            UpdateCameraFraming();
            SetStageActive(false);
        }

        private void CreatePreviewLight(string name, Vector3 localPos, Color col, float intensity, float range)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(transform, false);
            obj.transform.localPosition = localPos;
            Light l = obj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = col;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        private void SpawnPreviewSkater()
        {
            if (SkaterModPlugin.SkaterPrefab == null) return;

            _previewSkater = Instantiate(SkaterModPlugin.SkaterPrefab, _turntable);
            _previewSkater.name = "PreviewSkater";
            _previewSkater.transform.localPosition = Vector3.zero;
            _previewSkater.transform.localRotation = Quaternion.identity;

            Vector3 chestFwd, chestRight, chestUp;
            if (ChestLogoController.TryGetChestBasisWorld(_previewSkater.transform, out chestFwd, out chestRight, out chestUp))
            {
                Vector3 horizFwd = new Vector3(chestFwd.x, 0f, chestFwd.z);
                if (horizFwd.sqrMagnitude > 0.001f)
                {
                    float angleToCam = Vector3.SignedAngle(horizFwd.normalized, Vector3.forward, Vector3.up);
                    _previewSkater.transform.localRotation = Quaternion.Euler(0f, angleToCam, 0f);
                }
            }

            foreach (SkinnedMeshRenderer smr in _previewSkater.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.updateWhenOffscreen = true;
            }

            _previewAnimator = _previewSkater.GetComponent<Animator>();
            ApplyIdleAnimatorState();

            _marker = _previewSkater.AddComponent<SkaterModMarker>();
            _marker.IsPreviewSkater = true;
            _chestLogo = _previewSkater.AddComponent<ChestLogoController>();

            RefreshClonedHead();
        }

        private void ApplyIdleAnimatorState()
        {
            if (_previewAnimator == null) return;
            _previewAnimator.applyRootMotion = false;
            _previewAnimator.SetFloat("fSpeed", 0f);
            _previewAnimator.SetFloat("fTurn", 0f);
            _previewAnimator.SetFloat("fStrideSide", 0f);
            _previewAnimator.SetFloat("fAnimSpeed", 1f);
            _previewAnimator.SetBool("bIsSprinting", false);
            _previewAnimator.SetBool("bIsGrounded", true);
            _previewAnimator.SetBool("bIsSliding", false);
            _previewAnimator.SetBool("bIsStopping", false);
            _previewAnimator.SetBool("bIsJumping", false);
            _previewAnimator.SetBool("bIsSlipping", false);
            _previewAnimator.SetBool("bHasFallen", false);
            _previewAnimator.SetBool("bIsButterfly", false);
            _previewAnimator.Update(0f);
        }

        public void RefreshClonedHead()
        {
            if (_previewSkater == null) return;

            Transform headBone = PlayerBody_Spawn_Patch.FindChildRecursive(_previewSkater.transform, "mixamorig:Head");
            if (headBone == null) return;

            PlayerHead sourceHead = FindBestSourceHead();
            if (sourceHead == null) return;

            // Detach and immediately destroy previous clone so it never collides on the same frame
            if (_clonedHeadRoot != null)
            {
                _clonedHeadRoot.transform.SetParent(null);
                DestroyImmediate(_clonedHeadRoot);
                _clonedHeadRoot = null;
            }
            _clonedHelmetRenderers.Clear();
            _origHelmetBaseMaps.Clear();
            _origHelmetMainTexs.Clear();
            _previewNeckColor = DefaultSkinColor;

            GameObject tempInactive = new GameObject("TempInactiveHeadClone");
            tempInactive.SetActive(false);

            try
            {
                GameObject clone = Instantiate(sourceHead.gameObject, tempInactive.transform);
                clone.name = ClonedHeadRootName;

                Component[] allComponents = clone.GetComponentsInChildren<Component>(true);
                for (int i = allComponents.Length - 1; i >= 0; i--)
                {
                    Component c = allComponents[i];
                    if (c == null) continue;
                    if (c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer)
                        continue;
                    DestroyImmediate(c);
                }

                // Tag with marker component so ApplyAppearanceDirect NEVER touches any cloned head renderer
                clone.AddComponent<PreviewClonedHeadMarker>();

                var diag = new StringBuilder();
                SyncClonedHeadRecursive(sourceHead.transform, clone.transform, "", diag);
                ModLogger.LogOnce("preview_head_active_diag", "[PreviewHeadActiveDiag]\n" + diag.ToString());

                clone.transform.SetParent(headBone, false);
                clone.transform.localPosition = Vector3.zero;
                clone.transform.localRotation = Quaternion.identity;
                clone.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
                clone.SetActive(true);
                _clonedHeadRoot = clone;

                SampleNeckSkinTone(sourceHead.transform);
            }
            catch (Exception e)
            {
                ModLogger.Log($"[SkaterPreviewStage] Failed to clone PlayerHead: {e.Message}");
            }
            finally
            {
                DestroyImmediate(tempInactive);
            }
            PlayerBody_Spawn_Patch.CloneAndConformPreviewBackPlates(_previewSkater);
        }

        private void SyncClonedHeadRecursive(Transform src, Transform dst, string path, StringBuilder diag)
        {
            if (src == null || dst == null) return;

            dst.gameObject.layer = _previewSkater.layer;

            // Stop recursing when a parent cosmetic group (e.g. unequipped helmet/mask) is inactive
            bool srcActive = src.gameObject.activeSelf;
            dst.gameObject.SetActive(srcActive);
            if (!srcActive) return;

            string curPath = string.IsNullOrEmpty(path) ? src.name : (path + "/" + src.name);

            Renderer srcRend = src.GetComponent<Renderer>();
            Renderer dstRend = dst.GetComponent<Renderer>();

            if (srcRend != null && dstRend != null)
            {
                Material[] srcMats = srcRend.sharedMaterials;
                Material[] clonedMats = CloneMaterials(srcMats);
                dstRend.sharedMaterials = clonedMats;

                CopyAllPropertyBlocks(srcRend, dstRend, clonedMats.Length);

                dstRend.enabled = true;
                dstRend.forceRenderingOff = false;
                dstRend.shadowCastingMode = ShadowCastingMode.Off;

                SkinnedMeshRenderer dstSmr = dstRend as SkinnedMeshRenderer;
                if (dstSmr != null) dstSmr.updateWhenOffscreen = true;

                if (src.name.IndexOf("Helmet", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    src.name.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    _clonedHelmetRenderers.Add(dstRend);
                    foreach (Material m in clonedMats)
                    {
                        if (m == null) continue;
                        if (m.HasProperty("_BaseMap")) _origHelmetBaseMaps[m] = m.GetTexture("_BaseMap");
                        if (m.HasProperty("_MainTex")) _origHelmetMainTexs[m] = m.GetTexture("_MainTex");
                    }
                }

                string matInfo = clonedMats.Length > 0 && clonedMats[0] != null
                    ? $"{clonedMats[0].name} ({clonedMats[0].shader?.name}) col={clonedMats[0].color}"
                    : "none";
                diag.AppendLine($"  {curPath}: en={srcRend.enabled} mat=[{matInfo}]");
            }

            int count = Mathf.Min(src.childCount, dst.childCount);
            for (int i = 0; i < count; i++)
            {
                SyncClonedHeadRecursive(src.GetChild(i), dst.GetChild(i), curPath, diag);
            }
        }

        private void SampleNeckSkinTone(Transform sourceHeadTf)
        {
            Renderer headRend = PlayerBody_Spawn_Patch.FindHeadRenderer(sourceHeadTf);
            if (headRend == null) return;

            Color headTint = Color.white;
            if (headRend.HasPropertyBlock())
            {
                MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                headRend.GetPropertyBlock(mpb);
                if (mpb.HasColor("_BaseColor")) headTint = mpb.GetColor("_BaseColor");
                else if (mpb.HasColor("_Color")) headTint = mpb.GetColor("_Color");
                else if (headRend.sharedMaterial != null) headTint = headRend.sharedMaterial.color;
            }
            else if (headRend.sharedMaterial != null)
            {
                headTint = headRend.sharedMaterial.color;
            }

            headTint.a = 1f;
            _previewNeckColor = (headTint == Color.white)
                ? DefaultSkinColor
                : new Color(0.58f * headTint.r, 0.58f * headTint.g, 0.58f * headTint.b, 1f);
        }

        private static PlayerHead FindBestSourceHead()
        {
            PlayerHead[] allHeads = FindObjectsByType<PlayerHead>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (allHeads == null || allHeads.Length == 0) return null;

            foreach (PlayerHead h in allHeads)
            {
                if (h == null) continue;
                if (h.GetComponentInParent<LockerRoomPlayer>() != null) return h;
            }

            foreach (PlayerHead h in allHeads)
            {
                if (h == null) continue;
                Player p = h.GetComponentInParent<Player>();
                if (p != null && p.IsLocalPlayer) return h;
            }

            return allHeads[0];
        }

        private static Material[] CloneMaterials(Material[] srcMats)
        {
            if (srcMats == null) return new Material[0];
            Material[] copy = new Material[srcMats.Length];
            for (int i = 0; i < srcMats.Length; i++)
            {
                copy[i] = srcMats[i] != null ? new Material(srcMats[i]) : null;
            }
            return copy;
        }

        private static void CopyAllPropertyBlocks(Renderer src, Renderer dst, int submeshCount)
        {
            if (src == null || dst == null) return;
            MaterialPropertyBlock mpb = new MaterialPropertyBlock();

            if (src.HasPropertyBlock())
            {
                src.GetPropertyBlock(mpb);
                dst.SetPropertyBlock(mpb);
            }

            for (int i = 0; i < submeshCount; i++)
            {
                mpb.Clear();
                src.GetPropertyBlock(mpb, i);
                if (!mpb.isEmpty)
                {
                    dst.SetPropertyBlock(mpb, i);
                }
            }
        }

        public void SetStageActive(bool active)
        {
            _isActive = active;
            gameObject.SetActive(active);
            if (_camera != null) _camera.enabled = active;

            if (active)
            {
                ApplyIdleAnimatorState();
            }
        }

        public void ApplyAppearance(TeamAppearanceConfig config)
        {
            if (_marker == null || config == null) return;

            ModPlayerPatcher.ApplyAppearanceDirect(_marker, config);

            foreach (Renderer r in _previewSkater.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponentInParent<PreviewClonedHeadMarker>(true) != null ||
                    r.GetComponent<JerseyBackPlateMarker>() != null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m != null && m.name.StartsWith("Mat_Skin"))
                    {
                        SetMatColor(m, _previewNeckColor, 0f, 0.18f);
                    }
                }
            }

            Texture2D helmetTex = !string.IsNullOrEmpty(config.HelmetTexturePath)
                ? ChestLogoController.GetOrLoadTexture(config.HelmetTexturePath)
                : null;

            foreach (Renderer hr in _clonedHelmetRenderers)
            {
                if (hr == null) continue;
                foreach (Material hm in hr.sharedMaterials)
                {
                    if (hm == null) continue;
                    if (helmetTex != null)
                    {
                        if (hm.HasProperty("_BaseMap")) hm.SetTexture("_BaseMap", helmetTex);
                        if (hm.HasProperty("_MainTex")) hm.SetTexture("_MainTex", helmetTex);
                    }
                    else
                    {
                        Texture origBase;
                        if (_origHelmetBaseMaps.TryGetValue(hm, out origBase) && hm.HasProperty("_BaseMap"))
                            hm.SetTexture("_BaseMap", origBase);
                        Texture origMain;
                        if (_origHelmetMainTexs.TryGetValue(hm, out origMain) && hm.HasProperty("_MainTex"))
                            hm.SetTexture("_MainTex", origMain);
                    }
                }
            }

            _chestLogo?.ApplyLogo(config);
        }

        public void RotateBy(float deltaYawDegrees)
        {
            _currentYaw = Mathf.Repeat(_currentYaw + deltaYawDegrees, 360f);
            if (_turntable != null)
                _turntable.localRotation = Quaternion.Euler(0f, _currentYaw, 0f);
        }

        public void SetYaw(float yawDegrees)
        {
            _currentYaw = Mathf.Repeat(yawDegrees, 360f);
            if (_turntable != null)
                _turntable.localRotation = Quaternion.Euler(0f, _currentYaw, 0f);
        }

        public void AdjustZoom(float delta)
        {
            _zoom01 = Mathf.Clamp01(_zoom01 + delta);
            UpdateCameraFraming();
        }

        private void UpdateCameraFraming()
        {
            if (_camera == null) return;

            float camZ = Mathf.Lerp(3.95f, 1.75f, _zoom01);
            float camY = Mathf.Lerp(1.02f, 1.24f, _zoom01);
            float lookY = Mathf.Lerp(0.96f, 1.22f, _zoom01);

            _camera.transform.localPosition = new Vector3(0f, camY, camZ);
            _camera.transform.LookAt(transform.position + new Vector3(0f, lookY, 0f));
        }

        private void Update()
        {
            if (!_isActive || _turntable == null) return;

            if (AutoSpin)
            {
                _currentYaw = Mathf.Repeat(_currentYaw + Time.unscaledDeltaTime * 20f, 360f);
            }
            _turntable.localRotation = Quaternion.Euler(0f, _currentYaw, 0f);
        }

        private static void SetMatColor(Material mat, Color col, float metallic, float smoothness)
        {
            if (mat == null) return;
            mat.color = col;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        }

        private void OnDestroy()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (PreviewTexture != null)
            {
                PreviewTexture.Release();
                Destroy(PreviewTexture);
            }
        }
    }
}