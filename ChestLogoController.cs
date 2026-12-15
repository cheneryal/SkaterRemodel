using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SkaterMod
{
    /// <summary>
    /// Splits the front-facing Mat_Jersey_Primary triangles directly on the Torso SkinnedMeshRenderer,
    /// assigns orthographic front-chest UVs (keeping exact boneWeights/bindposes), and alpha-composites
    /// custom PNG logos directly onto an opaque JerseyPrimary texture so the logo is part of the jersey surface.
    /// </summary>
    public class ChestLogoController : MonoBehaviour
    {
        public const string ChestMaterialName = "Mat_Jersey_ChestLogo";

        private const int CompositeSize = 512;

        private SkinnedMeshRenderer _torsoSmr;
        private int _chestMaterialIndex = -1;
        private Mesh _runtimeTorsoMesh;
        private bool _setupAttempted;
        private bool _setupSucceeded;

        private struct CachedTexture
        {
            public Texture2D Texture;
            public long LastWriteTicks;
        }
        private static readonly Dictionary<string, CachedTexture> _rawTextureCache =
            new Dictionary<string, CachedTexture>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, Texture2D> _compositeCache =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        public static Texture2D GetOrLoadTexture(string pathOrRelative)
        {
            string fullPath = ResolveTexturePath(pathOrRelative);
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                return null;

            try
            {
                long ticks = File.GetLastWriteTimeUtc(fullPath).Ticks;
                CachedTexture cached;
                if (_rawTextureCache.TryGetValue(fullPath, out cached) &&
                    cached.Texture != null &&
                    cached.LastWriteTicks == ticks)
                {
                    return cached.Texture;
                }

                byte[] bytes = File.ReadAllBytes(fullPath);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!tex.LoadImage(bytes, false))
                {
                    Destroy(tex);
                    return null;
                }

                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.anisoLevel = 4;
                tex.Apply(true, false);

                if (cached.Texture != null) Destroy(cached.Texture);
                _rawTextureCache[fullPath] = new CachedTexture { Texture = tex, LastWriteTicks = ticks };
                return tex;
            }
            catch (Exception e)
            {
                ModLogger.Log($"[ChestLogo] Failed to load texture '{fullPath}': {e.Message}");
                return null;
            }
        }

        public static string ResolveTexturePath(string pathOrRelative)
        {
            if (string.IsNullOrWhiteSpace(pathOrRelative)) return null;
            if (Path.IsPathRooted(pathOrRelative)) return pathOrRelative;

            string inLogos = Path.Combine(ModConfigManager.LogosDirectory, pathOrRelative);
            if (File.Exists(inLogos)) return inLogos;

            string inCache = Path.Combine(ModConfigManager.ReskinLogoCacheDirectory, pathOrRelative);
            if (File.Exists(inCache)) return inCache;

            return inLogos;
        }

        /// <summary>
        /// Computes true humanoid front-chest direction in world space from skeleton bones.
        /// Uses Cross(Up, RightArm - LeftArm) matching this Mixamo rig's bone handedness.
        /// </summary>
        public static bool TryGetChestBasisWorld(Transform skaterRoot, out Vector3 forward, out Vector3 right, out Vector3 up)
        {
            forward = skaterRoot.forward;
            up = skaterRoot.up;
            right = Vector3.Cross(up, forward).normalized;

            Transform hips = PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:Hips");
            Transform head = PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:Head");
            Transform leftArm = PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:LeftArm")
                             ?? PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:LeftShoulder");
            Transform rightArm = PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:RightArm")
                              ?? PlayerBody_Spawn_Patch.FindChildRecursive(skaterRoot, "mixamorig:RightShoulder");

            if (hips == null || head == null || leftArm == null || rightArm == null)
                return false;

            Vector3 u = (head.position - hips.position).normalized;
            Vector3 r = (rightArm.position - leftArm.position).normalized;
            Vector3 f = Vector3.Cross(u, r); // Points straight out of the front chest
            if (f.sqrMagnitude < 1e-5f) return false;

            forward = f.normalized;
            right = Vector3.Cross(u, forward).normalized;
            up = Vector3.Cross(forward, right).normalized;
            return true;
        }

        public void ApplyLogo(TeamAppearanceConfig cfg)
        {
            if (cfg == null) return;
            if (!_setupAttempted) SetupTorsoChestSubmesh();
            if (!_setupSucceeded || _torsoSmr == null || _chestMaterialIndex < 0) return;

            // Always read the live material slot currently bound to _torsoSmr (never a stale reference)
            Material[] liveMats = _torsoSmr.sharedMaterials;
            if (liveMats == null || _chestMaterialIndex >= liveMats.Length) return;

            Material chestMat = liveMats[_chestMaterialIndex];
            if (chestMat == null) return;

            if (SkaterModPlugin.GameShader != null && chestMat.shader != SkaterModPlugin.GameShader)
            {
                chestMat.shader = SkaterModPlugin.GameShader;
            }

            Color jerseyBg = TeamAppearanceConfig.ParseHex(cfg.JerseyPrimary, Color.blue);
            if (chestMat.HasProperty("_Metallic")) chestMat.SetFloat("_Metallic", 0f);
            if (chestMat.HasProperty("_Smoothness")) chestMat.SetFloat("_Smoothness", 0.15f);

            bool hasLogo = cfg.ChestLogoEnabled && !string.IsNullOrWhiteSpace(cfg.ChestLogoPath);
            Texture2D logoTex = hasLogo ? GetOrLoadTexture(cfg.ChestLogoPath) : null;

            if (logoTex == null)
            {
                if (chestMat.HasProperty("_BaseMap")) chestMat.SetTexture("_BaseMap", null);
                if (chestMat.HasProperty("_MainTex")) chestMat.SetTexture("_MainTex", null);
                chestMat.mainTexture = null;
                chestMat.color = jerseyBg;
                if (chestMat.HasProperty("_BaseColor")) chestMat.SetColor("_BaseColor", jerseyBg);
                if (chestMat.HasProperty("_Color")) chestMat.SetColor("_Color", jerseyBg);
                return;
            }

            string fullPath = ResolveTexturePath(cfg.ChestLogoPath) ?? cfg.ChestLogoPath;
            long ticks = File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath).Ticks : 0L;
            Texture2D composited = GetOrBuildCompositeTexture(
                fullPath, ticks, logoTex, jerseyBg, cfg.ChestLogoScale, cfg.ChestLogoOffsetY);

            chestMat.color = Color.white;
            if (chestMat.HasProperty("_BaseColor")) chestMat.SetColor("_BaseColor", Color.white);
            if (chestMat.HasProperty("_Color")) chestMat.SetColor("_Color", Color.white);
            if (chestMat.HasProperty("_BaseMap")) chestMat.SetTexture("_BaseMap", composited);
            if (chestMat.HasProperty("_MainTex")) chestMat.SetTexture("_MainTex", composited);
            chestMat.mainTexture = composited;
        }

        private void SetupTorsoChestSubmesh()
        {
            _setupAttempted = true;
            _setupSucceeded = false;

            Transform torsoTf = PlayerBody_Spawn_Patch.FindChildRecursive(transform, "Torso");
            _torsoSmr = torsoTf != null ? torsoTf.GetComponent<SkinnedMeshRenderer>() : null;
            if (_torsoSmr == null || _torsoSmr.sharedMesh == null) return;

            Material[] origMats = _torsoSmr.sharedMaterials;
            int primarySubIdx = -1;
            for (int i = 0; i < origMats.Length; i++)
            {
                if (origMats[i] != null && origMats[i].name.StartsWith("Mat_Jersey_Primary"))
                {
                    primarySubIdx = i;
                    break;
                }
            }
            if (primarySubIdx < 0) return;

            Mesh src = _torsoSmr.sharedMesh;
            if (primarySubIdx >= src.subMeshCount) return;

            Vector3 forwardBind, rightBind, upBind;
            if (!TryGetChestBasisBindSpace(_torsoSmr, out forwardBind, out rightBind, out upBind))
            {
                ModLogger.Log("[ChestLogo] Could not resolve bind-space chest basis on Torso.");
                return;
            }

            Vector3[] srcVerts = src.vertices;
            Vector3[] srcNormals = src.normals;
            Vector4[] srcTangents = src.tangents;
            Vector2[] srcUvs = src.uv;
            Color[] srcColors = src.colors;
            BoneWeight[] srcWeights = src.boneWeights;

            bool hasNormals = srcNormals != null && srcNormals.Length == srcVerts.Length;
            bool hasTangents = srcTangents != null && srcTangents.Length == srcVerts.Length;
            bool hasUvs = srcUvs != null && srcUvs.Length == srcVerts.Length;
            bool hasColors = srcColors != null && srcColors.Length == srcVerts.Length;
            bool hasWeights = srcWeights != null && srcWeights.Length == srcVerts.Length;

            int[] primaryTris = src.GetTriangles(primarySubIdx);
            if (primaryTris == null || primaryTris.Length < 3) return;

            float zMin = float.MaxValue, zMax = float.MinValue;
            for (int i = 0; i < primaryTris.Length; i++)
            {
                float z = Vector3.Dot(srcVerts[primaryTris[i]], forwardBind);
                if (z < zMin) zMin = z;
                if (z > zMax) zMax = z;
            }
            float zMid = (zMin + zMax) * 0.5f;

            var frontTris = new List<int>();
            var remainingPrimaryTris = new List<int>();

            float chestMinX = float.MaxValue, chestMaxX = float.MinValue;
            float chestMinY = float.MaxValue, chestMaxY = float.MinValue;

            for (int i = 0; i < primaryTris.Length; i += 3)
            {
                int i0 = primaryTris[i];
                int i1 = primaryTris[i + 1];
                int i2 = primaryTris[i + 2];

                Vector3 v0 = srcVerts[i0];
                Vector3 v1 = srcVerts[i1];
                Vector3 v2 = srcVerts[i2];
                Vector3 center = (v0 + v1 + v2) * (1f / 3f);

                Vector3 triNormal = hasNormals
                    ? (srcNormals[i0] + srcNormals[i1] + srcNormals[i2]).normalized
                    : Vector3.Cross(v1 - v0, v2 - v0).normalized;

                float facing = Vector3.Dot(triNormal, forwardBind);
                float depth = Vector3.Dot(center, forwardBind);

                if (facing > 0.30f && depth > zMid)
                {
                    frontTris.Add(i0);
                    frontTris.Add(i1);
                    frontTris.Add(i2);

                    UpdateChestBounds(v0, rightBind, upBind, ref chestMinX, ref chestMaxX, ref chestMinY, ref chestMaxY);
                    UpdateChestBounds(v1, rightBind, upBind, ref chestMinX, ref chestMaxX, ref chestMinY, ref chestMaxY);
                    UpdateChestBounds(v2, rightBind, upBind, ref chestMinX, ref chestMaxX, ref chestMinY, ref chestMaxY);
                }
                else
                {
                    remainingPrimaryTris.Add(i0);
                    remainingPrimaryTris.Add(i1);
                    remainingPrimaryTris.Add(i2);
                }
            }

            if (frontTris.Count < 3)
            {
                ModLogger.Log("[ChestLogo] No front-facing Mat_Jersey_Primary triangles found on Torso.");
                return;
            }

            float chestCenterX = (chestMinX + chestMaxX) * 0.5f;
            float chestCenterY = (chestMinY + chestMaxY) * 0.5f;
            float chestWidth = Mathf.Max(0.01f, chestMaxX - chestMinX);
            float chestHeight = Mathf.Max(0.01f, chestMaxY - chestMinY);
            float canvasSpan = Mathf.Max(chestWidth, chestHeight) * 1.02f;

            var newVerts = new List<Vector3>(srcVerts);
            var newNormals = hasNormals ? new List<Vector3>(srcNormals) : null;
            var newTangents = hasTangents ? new List<Vector4>(srcTangents) : null;
            var newUvs = new List<Vector2>(hasUvs ? srcUvs : new Vector2[srcVerts.Length]);
            var newColors = hasColors ? new List<Color>(srcColors) : null;
            var newWeights = hasWeights ? new List<BoneWeight>(srcWeights) : null;

            var remappedVerts = new Dictionary<int, int>();
            int[] remappedFrontTris = new int[frontTris.Count];

            for (int i = 0; i < frontTris.Count; i++)
            {
                int origIdx = frontTris[i];
                int dupIdx;
                if (!remappedVerts.TryGetValue(origIdx, out dupIdx))
                {
                    dupIdx = newVerts.Count;
                    remappedVerts[origIdx] = dupIdx;

                    Vector3 vp = srcVerts[origIdx];
                    newVerts.Add(vp);
                    if (newNormals != null) newNormals.Add(srcNormals[origIdx]);
                    if (newTangents != null) newTangents.Add(srcTangents[origIdx]);
                    if (newColors != null) newColors.Add(srcColors[origIdx]);
                    if (newWeights != null) newWeights.Add(srcWeights[origIdx]);

                    float x = Vector3.Dot(vp, rightBind);
                    float y = Vector3.Dot(vp, upBind);
                    float u = 0.5f - (x - chestCenterX) / canvasSpan;
                    float v = 0.5f + (y - chestCenterY) / canvasSpan;
                    newUvs.Add(new Vector2(u, v));
                }
                remappedFrontTris[i] = dupIdx;
            }

            _runtimeTorsoMesh = new Mesh { name = src.name + "_WithChestUV" };
            _runtimeTorsoMesh.vertices = newVerts.ToArray();
            if (newNormals != null) _runtimeTorsoMesh.normals = newNormals.ToArray();
            if (newTangents != null) _runtimeTorsoMesh.tangents = newTangents.ToArray();
            _runtimeTorsoMesh.uv = newUvs.ToArray();
            if (newColors != null) _runtimeTorsoMesh.colors = newColors.ToArray();
            if (newWeights != null) _runtimeTorsoMesh.boneWeights = newWeights.ToArray();
            _runtimeTorsoMesh.bindposes = src.bindposes;

            int oldSubCount = src.subMeshCount;
            _runtimeTorsoMesh.subMeshCount = oldSubCount + 1;
            for (int s = 0; s < oldSubCount; s++)
            {
                if (s == primarySubIdx)
                    _runtimeTorsoMesh.SetTriangles(remainingPrimaryTris, s);
                else
                    _runtimeTorsoMesh.SetTriangles(src.GetTriangles(s), s);
            }
            _runtimeTorsoMesh.SetTriangles(remappedFrontTris, oldSubCount);
            _runtimeTorsoMesh.RecalculateBounds();

            _torsoSmr.sharedMesh = _runtimeTorsoMesh;

            Material baseMat = origMats[primarySubIdx];
            Material chestMat = new Material(baseMat) { name = ChestMaterialName };
            if (SkaterModPlugin.GameShader != null)
            {
                chestMat.shader = SkaterModPlugin.GameShader;
            }

            Material[] expandedMats = new Material[origMats.Length + 1];
            Array.Copy(origMats, expandedMats, origMats.Length);
            expandedMats[origMats.Length] = chestMat;
            _torsoSmr.sharedMaterials = expandedMats;

            _chestMaterialIndex = origMats.Length;
            _setupSucceeded = true;
        }

        private static bool TryGetChestBasisBindSpace(
            SkinnedMeshRenderer smr,
            out Vector3 forwardBind,
            out Vector3 rightBind,
            out Vector3 upBind)
        {
            forwardBind = Vector3.forward;
            rightBind = Vector3.right;
            upBind = Vector3.up;

            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = smr.sharedMesh.bindposes;
            if (bones == null || bindposes == null || bones.Length != bindposes.Length)
                return false;

            int hipsIdx = FindBoneIndex(bones, "mixamorig:Hips");
            int headIdx = FindBoneIndex(bones, "mixamorig:Head");
            if (headIdx < 0) headIdx = FindBoneIndex(bones, "mixamorig:Neck");
            if (headIdx < 0) headIdx = FindBoneIndex(bones, "mixamorig:Spine2");

            int leftArmIdx = FindBoneIndex(bones, "mixamorig:LeftArm");
            if (leftArmIdx < 0) leftArmIdx = FindBoneIndex(bones, "mixamorig:LeftShoulder");
            int rightArmIdx = FindBoneIndex(bones, "mixamorig:RightArm");
            if (rightArmIdx < 0) rightArmIdx = FindBoneIndex(bones, "mixamorig:RightShoulder");

            if (hipsIdx < 0 || headIdx < 0 || leftArmIdx < 0 || rightArmIdx < 0)
                return false;

            Vector3 pHips = bindposes[hipsIdx].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 pHead = bindposes[headIdx].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 pLeft = bindposes[leftArmIdx].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 pRight = bindposes[rightArmIdx].inverse.MultiplyPoint3x4(Vector3.zero);

            Vector3 u = (pHead - pHips).normalized;
            Vector3 r = (pRight - pLeft).normalized;
            Vector3 f = Vector3.Cross(u, r); // Points straight out of the front chest
            if (f.sqrMagnitude < 1e-6f) return false;

            forwardBind = f.normalized;
            rightBind = Vector3.Cross(u, forwardBind).normalized;
            upBind = Vector3.Cross(forwardBind, rightBind).normalized;
            return true;
        }

        private static int FindBoneIndex(Transform[] bones, string name)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && bones[i].name == name) return i;
            }
            return -1;
        }

        private static void UpdateChestBounds(
            Vector3 v, Vector3 rightAxis, Vector3 upAxis,
            ref float minX, ref float maxX, ref float minY, ref float maxY)
        {
            float x = Vector3.Dot(v, rightAxis);
            float y = Vector3.Dot(v, upAxis);
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        private static Texture2D GetOrBuildCompositeTexture(
            string fullPath, long ticks, Texture2D logoTex, Color jerseyBg, float scale, float offsetY)
        {
            string bgHex = TeamAppearanceConfig.ToHex(jerseyBg);
            string key = string.Format("{0}|{1}|{2}|{3:F3}|{4:F3}", fullPath, ticks, bgHex, scale, offsetY);

            Texture2D existing;
            if (_compositeCache.TryGetValue(key, out existing) && existing != null)
            {
                return existing;
            }

            if (_compositeCache.Count > 24)
            {
                foreach (var kv in _compositeCache)
                {
                    if (kv.Value != null) Destroy(kv.Value);
                }
                _compositeCache.Clear();
            }

            Texture2D tex = new Texture2D(CompositeSize, CompositeSize, TextureFormat.RGBA32, true, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;

            Color bgOpaque = new Color(jerseyBg.r, jerseyBg.g, jerseyBg.b, 1f);
            Color[] pixels = new Color[CompositeSize * CompositeSize];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = bgOpaque;

            float aspect = (logoTex.height > 0) ? ((float)logoTex.width / logoTex.height) : 1f;
            float baseFrac = 0.62f * Mathf.Clamp(scale, 0.35f, 1.85f);
            float fracW = aspect >= 1f ? baseFrac : baseFrac * aspect;
            float fracH = aspect >= 1f ? baseFrac / aspect : baseFrac;

            float centerU = 0.5f;
            float centerV = 0.5f + offsetY * 3.0f;

            float uMin = centerU - fracW * 0.5f;
            float uMax = centerU + fracW * 0.5f;
            float vMin = centerV - fracH * 0.5f;
            float vMax = centerV + fracH * 0.5f;

            int pxStart = Mathf.Clamp(Mathf.FloorToInt(uMin * CompositeSize), 1, CompositeSize - 2);
            int pxEnd = Mathf.Clamp(Mathf.CeilToInt(uMax * CompositeSize), 1, CompositeSize - 2);
            int pyStart = Mathf.Clamp(Mathf.FloorToInt(vMin * CompositeSize), 1, CompositeSize - 2);
            int pyEnd = Mathf.Clamp(Mathf.CeilToInt(vMax * CompositeSize), 1, CompositeSize - 2);

            float invW = 1f / Mathf.Max(0.0001f, uMax - uMin);
            float invH = 1f / Mathf.Max(0.0001f, vMax - vMin);

            for (int py = pyStart; py <= pyEnd; py++)
            {
                float v = (py + 0.5f) / CompositeSize;
                float lv = (v - vMin) * invH;
                if (lv < 0f || lv > 1f) continue;

                int rowOffset = py * CompositeSize;
                for (int px = pxStart; px <= pxEnd; px++)
                {
                    float u = (px + 0.5f) / CompositeSize;
                    float lu = (u - uMin) * invW;
                    if (lu < 0f || lu > 1f) continue;

                    Color src = logoTex.GetPixelBilinear(lu, lv);
                    float a = Mathf.Clamp01(src.a);
                    if (a > 0.002f)
                    {
                        float invA = 1f - a;
                        pixels[rowOffset + px] = new Color(
                            src.r * a + bgOpaque.r * invA,
                            src.g * a + bgOpaque.g * invA,
                            src.b * a + bgOpaque.b * invA,
                            1f
                        );
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(true, false);

            _compositeCache[key] = tex;
            return tex;
        }

        private void OnDestroy()
        {
            if (_runtimeTorsoMesh != null) Destroy(_runtimeTorsoMesh);
        }
    }
}