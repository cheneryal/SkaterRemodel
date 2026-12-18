using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SkaterMod
{
    /// <summary>
    /// Marks generated skinned nameplate / number renderers so ModPlayerPatcher
    /// does not overwrite their TextMeshPro font materials with team jersey colors.
    /// </summary>
    internal class JerseyBackPlateMarker : MonoBehaviour { }

    /// <summary>
    /// Conforms the vanilla Username and Number text meshes tightly onto the skater's
    /// curved jersey back and skins them to the skater's rig so they flex with the torso.
    /// </summary>
    public class JerseyBackPlateConformer : MonoBehaviour
    {
        private class PlateBinding
        {
            public string Label;
            public Transform SourceTransform;
            public MeshFilter SourceFilter;
            public Renderer SourceRenderer;
            public float MaxWidth;
            public float MaxHeight;

            public GameObject OutputObject;
            public SkinnedMeshRenderer OutputSkinnedRenderer;
            public MeshFilter FallbackFilter;
            public MeshRenderer FallbackRenderer;
            public Mesh GeneratedMesh;

            // Change detection signature
            public int LastVertCount = -1;
            public Bounds LastBounds;
            public Vector3 LastFirstVert;
            public Color32 LastFirstColor;
            public Material LastMainMaterial;
        }

        private Transform spine2Bone;
        private SkinnedMeshRenderer jerseySMR;
        private bool canSkinToJersey = false;

        // Cached bind-pose jersey geometry near the back torso
        private Vector3[] jerseyVerts;
        private Vector3[] jerseyNormals;
        private BoneWeight[] jerseyWeights;
        private Matrix4x4[] jerseyBindposes;
        private Matrix4x4 spine2ToBindMesh;
        private int[] torsoTriangles;

        private readonly List<PlateBinding> plates = new List<PlateBinding>();
        private float checkTimer = 0f;

        // --- Surface Conforming & Proportions Tuning ---
        private const float SurfaceNormalOffset = 0.005f;   // 5mm off jersey facets: flush with zero z-fighting
        private const float MaxSubdivEdgeLen = 0.032f;      // Subdivide tall/wide glyphs so they curve smoothly
        private const int MaxSubdivPasses = 3;

        private const float MaxNameplateWidth = 0.34f;      // Keeps long names inside shoulder seams
        private const float MaxNameplateHeight = 0.14f;
        private const float MaxNumberWidth = 0.28f;
        private const float MaxNumberHeight = 0.30f;

        // Fallback cylinder wrap (used only if skater FBX Read/Write is disabled)
        private const float FallbackCylinderRadius = 0.23f;
        private const float FallbackZPullIn = 0.035f;

        public bool ForceHidden { get; set; } = false;
        private float bindUnitScale = 1f;

        public void Initialize(Transform spine2, Transform usernameTransform, Transform numberTransform)
        {
            ClearPlates();
            this.spine2Bone = spine2;
            CacheJerseySkinnedMesh();

            if (usernameTransform != null)
            {
                AddPlate("Username_BackPlate", usernameTransform, MaxNameplateWidth, MaxNameplateHeight);
            }
            if (numberTransform != null)
            {
                AddPlate("Number_BackPlate", numberTransform, MaxNumberWidth, MaxNumberHeight);
            }

            TryRebuildAll(force: true);
        }

        public void ClearPlates()
        {
            for (int i = 0; i < plates.Count; i++)
            {
                if (plates[i].GeneratedMesh != null) Destroy(plates[i].GeneratedMesh);
                if (plates[i].OutputObject != null) Destroy(plates[i].OutputObject);
            }
            plates.Clear();
            canSkinToJersey = false;
        }

        private void CacheJerseySkinnedMesh()
        {
            if (spine2Bone == null) return;

            SkinnedMeshRenderer best = null;
            int bestPriority = -1;
            int bestVerts = 0;

            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (smr.GetComponentInParent<PlayerHead>(true) != null) continue;
                if (smr.GetComponentInParent<PlayerLegPad>(true) != null) continue;
                if (smr.GetComponent<JerseyBackPlateMarker>() != null) continue;

                Transform[] bones = smr.bones;
                if (bones == null || Array.IndexOf(bones, spine2Bone) < 0) continue;

                string n = smr.gameObject.name;

                // Explicitly skip limbs & gear that share the same armature
                if (n.IndexOf("Glove", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Skate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Blade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Neck", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Groin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                int priority = 0;
                if (string.Equals(n, "Torso", StringComparison.OrdinalIgnoreCase)) priority = 3;
                else if (n.IndexOf("Torso", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Jersey", StringComparison.OrdinalIgnoreCase) >= 0) priority = 2;
                else if (n.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0) priority = 1;

                int vc = smr.sharedMesh.vertexCount;
                if (priority > bestPriority || (priority == bestPriority && vc > bestVerts))
                {
                    bestPriority = priority;
                    bestVerts = vc;
                    best = smr;
                }
            }

            if (best == null)
            {
                ModLogger.LogOnce("backplate_nosmr", "[BackPlate] No Torso SkinnedMeshRenderer found; using curved fallback.");
                return;
            }

            jerseySMR = best;
            Mesh mesh = jerseySMR.sharedMesh;

            if (!mesh.isReadable)
            {
                ModLogger.LogOnce("backplate_notreadable",
                    "[BackPlate] Skater FBX mesh is not Read/Write enabled. Using curved fallback. " +
                    "Enable 'Read/Write' in Unity FBX Model Import Settings for exact skinned back-conforming.");
                return;
            }

            int spineIdx = Array.IndexOf(jerseySMR.bones, spine2Bone);
            jerseyBindposes = mesh.bindposes;
            if (spineIdx < 0 || jerseyBindposes == null || spineIdx >= jerseyBindposes.Length) return;

            jerseyVerts = mesh.vertices;
            jerseyNormals = mesh.normals;
            jerseyWeights = mesh.boneWeights;
            if (jerseyWeights == null || jerseyWeights.Length != jerseyVerts.Length) return;

            // Exact mapping from spine2Bone local space -> jerseySMR bind-pose mesh space
            spine2ToBindMesh = jerseyBindposes[spineIdx].inverse;
            bindUnitScale = Mathf.Max(spine2ToBindMesh.MultiplyVector(Vector3.forward).magnitude, 0.0001f);

            // Pre-filter triangles within torso radius of Spine2 (scaled into bind-pose units)
            Vector3 torsoCenterBind = spine2ToBindMesh.MultiplyPoint3x4(Vector3.zero);
            float maxRadius = 0.65f * bindUnitScale;
            float maxRadiusSq = maxRadius * maxRadius;
            int[] allTris = mesh.triangles;
            List<int> filtered = new List<int>(allTris.Length / 2);

            for (int i = 0; i < allTris.Length; i += 3)
            {
                int i0 = allTris[i];
                int i1 = allTris[i + 1];
                int i2 = allTris[i + 2];
                Vector3 c = (jerseyVerts[i0] + jerseyVerts[i1] + jerseyVerts[i2]) * (1f / 3f);
                if ((c - torsoCenterBind).sqrMagnitude <= maxRadiusSq)
                {
                    filtered.Add(i0);
                    filtered.Add(i1);
                    filtered.Add(i2);
                }
            }

            torsoTriangles = filtered.Count > 0 ? filtered.ToArray() : allTris;
            canSkinToJersey = torsoTriangles.Length >= 3;

            ModLogger.LogOnce("backplate_bound_smr",
                $"[BackPlate] Bound to '{jerseySMR.name}' (verts={jerseyVerts.Length}, tris={torsoTriangles.Length / 3}, bindScale={bindUnitScale:F4})");
        }

        private void AddPlate(string label, Transform sourceTransform, float maxWidth, float maxHeight)
        {
            MeshFilter mf = sourceTransform.GetComponentInChildren<MeshFilter>(true);
            Renderer rend = sourceTransform.GetComponentInChildren<Renderer>(true);
            if (mf == null || rend == null) return;

            var binding = new PlateBinding
            {
                Label = label,
                SourceTransform = sourceTransform,
                SourceFilter = mf,
                SourceRenderer = rend,
                MaxWidth = maxWidth,
                MaxHeight = maxHeight
            };

            // Hide original floating renderer while keeping GameObject & component enabled
            // so TextMeshPro continues regenerating meshes when text or jersey color changes.
            rend.forceRenderingOff = true;
            rend.shadowCastingMode = ShadowCastingMode.Off;

            GameObject plateGo = new GameObject(label);
            plateGo.AddComponent<JerseyBackPlateMarker>();
            int targetLayer = jerseySMR != null ? jerseySMR.gameObject.layer : gameObject.layer;
            plateGo.layer = targetLayer;
            binding.OutputObject = plateGo;

            if (canSkinToJersey && jerseySMR != null)
            {
                plateGo.transform.SetParent(jerseySMR.transform.parent, false);
                plateGo.transform.localPosition = jerseySMR.transform.localPosition;
                plateGo.transform.localRotation = jerseySMR.transform.localRotation;
                plateGo.transform.localScale = jerseySMR.transform.localScale;

                var smr = plateGo.AddComponent<SkinnedMeshRenderer>();
                smr.bones = jerseySMR.bones;
                smr.rootBone = jerseySMR.rootBone;
                smr.updateWhenOffscreen = jerseySMR.updateWhenOffscreen;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = true;
                smr.sharedMaterials = rend.sharedMaterials;
                binding.OutputSkinnedRenderer = smr;
            }
            else
            {
                plateGo.transform.SetParent(spine2Bone, false);
                plateGo.transform.localPosition = Vector3.zero;
                plateGo.transform.localRotation = Quaternion.identity;
                plateGo.transform.localScale = Vector3.one;

                binding.FallbackFilter = plateGo.AddComponent<MeshFilter>();
                var mr = plateGo.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
                mr.sharedMaterials = rend.sharedMaterials;
                binding.FallbackRenderer = mr;
            }

            plates.Add(binding);
        }

        void LateUpdate()
        {
            int targetLayer = jerseySMR != null ? jerseySMR.gameObject.layer : gameObject.layer;
            bool shouldShow = !ForceHidden && (jerseySMR == null || jerseySMR.enabled);
            bool anyUnbuilt = false;

            for (int i = 0; i < plates.Count; i++)
            {
                var p = plates[i];
                if (p.SourceRenderer != null && !p.SourceRenderer.forceRenderingOff)
                {
                    p.SourceRenderer.forceRenderingOff = true;
                }
                if (p.OutputSkinnedRenderer != null && p.OutputSkinnedRenderer.enabled != shouldShow)
                {
                    p.OutputSkinnedRenderer.enabled = shouldShow;
                }
                if (p.FallbackRenderer != null && p.FallbackRenderer.enabled != shouldShow)
                {
                    p.FallbackRenderer.enabled = shouldShow;
                }
                if (p.OutputObject != null && p.OutputObject.layer != targetLayer)
                {
                    p.OutputObject.layer = targetLayer;
                }
                if (p.LastVertCount <= 0)
                {
                    anyUnbuilt = true;
                }
            }

            if (anyUnbuilt)
            {
                TryRebuildAll(force: true);
                return;
            }

            checkTimer -= Time.deltaTime;
            if (checkTimer <= 0f)
            {
                checkTimer = 0.15f;
                TryRebuildAll(force: false);
            }
        }

        private void TryRebuildAll(bool force)
        {
            for (int i = 0; i < plates.Count; i++)
            {
                PlateBinding p = plates[i];
                if (p.SourceFilter == null || p.SourceRenderer == null) continue;

                Mesh srcMesh = p.SourceFilter.sharedMesh;
                if (srcMesh == null || srcMesh.vertexCount == 0) continue;

                // Keep materials in sync
                Material mainMat = p.SourceRenderer.sharedMaterial;
                bool matChanged = mainMat != p.LastMainMaterial;
                if (matChanged)
                {
                    p.LastMainMaterial = mainMat;
                    if (p.OutputSkinnedRenderer != null) p.OutputSkinnedRenderer.sharedMaterials = p.SourceRenderer.sharedMaterials;
                    if (p.FallbackRenderer != null) p.FallbackRenderer.sharedMaterials = p.SourceRenderer.sharedMaterials;
                }

                // Detect if TMP updated geometry or vertex colors
                bool needsRebuild = force || srcMesh.vertexCount != p.LastVertCount || srcMesh.bounds != p.LastBounds;
                if (!needsRebuild && srcMesh.isReadable)
                {
                    var verts = srcMesh.vertices;
                    var cols = srcMesh.colors32;
                    if (verts.Length > 0 && verts[0] != p.LastFirstVert) needsRebuild = true;
                    if (cols != null && cols.Length > 0 && !ColorsEqual(cols[0], p.LastFirstColor)) needsRebuild = true;
                }

                if (!needsRebuild) continue;

                if (!srcMesh.isReadable)
                {
                    // If TMP mesh itself isn't readable, unhide source as safety net
                    p.SourceRenderer.forceRenderingOff = false;
                    continue;
                }

                RebuildPlateMesh(p, srcMesh);
            }
        }

        private void RebuildPlateMesh(PlateBinding p, Mesh srcMesh)
        {
            Vector3[] srcVerts = srcMesh.vertices;
            Color32[] srcColors = srcMesh.colors32;
            p.LastVertCount = srcVerts.Length;
            p.LastBounds = srcMesh.bounds;
            p.LastFirstVert = srcVerts.Length > 0 ? srcVerts[0] : Vector3.zero;
            p.LastFirstColor = (srcColors != null && srcColors.Length > 0) ? srcColors[0] : default;

            // Compute matrix from the actual MeshFilter transform into Spine2 local space
            Matrix4x4 meshToSpine2 = GetLocalMatrixRelativeTo(p.SourceFilter.transform, spine2Bone);

            // Transform source vertices to Spine2 space and clamp excessive width/height cleanly
            Vector3[] spineVerts = new Vector3[srcVerts.Length];
            Vector3 minB = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 maxB = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (int i = 0; i < srcVerts.Length; i++)
            {
                Vector3 v = meshToSpine2.MultiplyPoint3x4(srcVerts[i]);
                spineVerts[i] = v;
                minB = Vector3.Min(minB, v);
                maxB = Vector3.Max(maxB, v);
            }

            Vector3 center = (minB + maxB) * 0.5f;
            float width = maxB.x - minB.x;
            float height = maxB.y - minB.y;
            float scaleX = (width > p.MaxWidth && width > 0.001f) ? (p.MaxWidth / width) : 1f;
            float scaleY = (height > p.MaxHeight && height > 0.001f) ? (p.MaxHeight / height) : 1f;

            if (scaleX < 0.999f || scaleY < 0.999f)
            {
                for (int i = 0; i < spineVerts.Length; i++)
                {
                    Vector3 d = spineVerts[i] - center;
                    d.x *= scaleX;
                    d.y *= scaleY;
                    spineVerts[i] = center + d;
                }
            }

            // Read all 4 UV channels as Vector4 to preserve TextMeshPro SDF atlas & scale data
            List<Vector4>[] srcUVs = new List<Vector4>[4];
            bool[] hasUV = new bool[4];
            for (int ch = 0; ch < 4; ch++)
            {
                srcUVs[ch] = new List<Vector4>();
                srcMesh.GetUVs(ch, srcUVs[ch]);
                hasUV[ch] = srcUVs[ch].Count == srcVerts.Length;
            }

            bool hasColors = srcColors != null && srcColors.Length == srcVerts.Length;
            int subMeshCount = Mathf.Max(1, srcMesh.subMeshCount);

            // Subdivide large glyph triangles so letters/numbers curve cleanly across torso facets
            List<Vector3> outVerts = new List<Vector3>(spineVerts);
            List<Color32> outColors = hasColors ? new List<Color32>(srcColors) : null;
            List<Vector4>[] outUVs = new List<Vector4>[4];
            for (int ch = 0; ch < 4; ch++)
                outUVs[ch] = hasUV[ch] ? new List<Vector4>(srcUVs[ch]) : null;

            List<int>[] subTris = new List<int>[subMeshCount];
            for (int s = 0; s < subMeshCount; s++)
            {
                subTris[s] = new List<int>(srcMesh.GetTriangles(s));
            }

            SubdivideTriangles(outVerts, outColors, outUVs, subTris);

            Vector3[] finalVerts = new Vector3[outVerts.Count];
            Vector3[] finalNormals = new Vector3[outVerts.Count];
            BoneWeight[] finalWeights = canSkinToJersey ? new BoneWeight[outVerts.Count] : null;

            float backSign = Mathf.Abs(center.z) > 0.001f ? Mathf.Sign(center.z) : 1f;

            if (canSkinToJersey)
            {
                for (int i = 0; i < outVerts.Count; i++)
                {
                    ProjectAndSkinVertex(
                        outVerts[i],
                        backSign,
                        out finalVerts[i],
                        out finalNormals[i],
                        out finalWeights[i]);
                }
            }
            else
            {
                // Curved cylinder fallback in Spine2 space
                for (int i = 0; i < outVerts.Count; i++)
                {
                    Vector3 v = outVerts[i];
                    float x = v.x;
                    float arcDrop = FallbackCylinderRadius - Mathf.Sqrt(Mathf.Max(0.001f, FallbackCylinderRadius * FallbackCylinderRadius - x * x));
                    v.z = v.z - backSign * (FallbackZPullIn + arcDrop);
                    finalVerts[i] = v;
                    finalNormals[i] = new Vector3(x / FallbackCylinderRadius, 0f, backSign).normalized;
                }
            }

            if (p.GeneratedMesh != null) Destroy(p.GeneratedMesh);

            Mesh newMesh = new Mesh
            {
                name = p.Label + "_Mesh"
            };
            newMesh.vertices = finalVerts;
            newMesh.normals = finalNormals;

            if (outColors != null) newMesh.colors32 = outColors.ToArray();
            for (int ch = 0; ch < 4; ch++)
            {
                if (outUVs[ch] != null) newMesh.SetUVs(ch, outUVs[ch]);
            }

            newMesh.subMeshCount = subMeshCount;
            for (int s = 0; s < subMeshCount; s++)
            {
                newMesh.SetTriangles(subTris[s], s);
            }

            if (canSkinToJersey)
            {
                newMesh.boneWeights = finalWeights;
                newMesh.bindposes = jerseyBindposes;
                newMesh.RecalculateBounds();
                p.OutputSkinnedRenderer.sharedMesh = newMesh;
                p.OutputSkinnedRenderer.localBounds = jerseySMR.localBounds;
            }
            else
            {
                newMesh.RecalculateBounds();
                p.FallbackFilter.sharedMesh = newMesh;
            }

            p.GeneratedMesh = newMesh;
        }

        private void SubdivideTriangles(
            List<Vector3> verts,
            List<Color32> colors,
            List<Vector4>[] uvs,
            List<int>[] subTris)
        {
            float maxEdgeSq = MaxSubdivEdgeLen * MaxSubdivEdgeLen;

            for (int pass = 0; pass < MaxSubdivPasses; pass++)
            {
                bool anySplit = false;

                for (int s = 0; s < subTris.Length; s++)
                {
                    List<int> src = subTris[s];
                    List<int> dst = new List<int>(src.Count);

                    for (int t = 0; t < src.Count; t += 3)
                    {
                        int i0 = src[t];
                        int i1 = src[t + 1];
                        int i2 = src[t + 2];

                        float d01 = (verts[i1] - verts[i0]).sqrMagnitude;
                        float d12 = (verts[i2] - verts[i1]).sqrMagnitude;
                        float d20 = (verts[i0] - verts[i2]).sqrMagnitude;
                        float maxD = Mathf.Max(d01, Mathf.Max(d12, d20));

                        if (maxD <= maxEdgeSq)
                        {
                            dst.Add(i0);
                            dst.Add(i1);
                            dst.Add(i2);
                            continue;
                        }

                        anySplit = true;
                        // Split longest edge cleanly into 2 triangles
                        if (d01 >= d12 && d01 >= d20)
                        {
                            int m = AddMidpointVertex(i0, i1, verts, colors, uvs);
                            dst.Add(i0); dst.Add(m); dst.Add(i2);
                            dst.Add(m); dst.Add(i1); dst.Add(i2);
                        }
                        else if (d12 >= d01 && d12 >= d20)
                        {
                            int m = AddMidpointVertex(i1, i2, verts, colors, uvs);
                            dst.Add(i0); dst.Add(i1); dst.Add(m);
                            dst.Add(i0); dst.Add(m); dst.Add(i2);
                        }
                        else
                        {
                            int m = AddMidpointVertex(i2, i0, verts, colors, uvs);
                            dst.Add(i0); dst.Add(i1); dst.Add(m);
                            dst.Add(m); dst.Add(i1); dst.Add(i2);
                        }
                    }

                    subTris[s] = dst;
                }

                if (!anySplit) break;
            }
        }

        private static int AddMidpointVertex(
            int a, int b,
            List<Vector3> verts,
            List<Color32> colors,
            List<Vector4>[] uvs)
        {
            int idx = verts.Count;
            verts.Add((verts[a] + verts[b]) * 0.5f);

            if (colors != null)
            {
                colors.Add(Color32.Lerp(colors[a], colors[b], 0.5f));
            }

            for (int ch = 0; ch < 4; ch++)
            {
                if (uvs[ch] != null)
                {
                    uvs[ch].Add((uvs[ch][a] + uvs[ch][b]) * 0.5f);
                }
            }

            return idx;
        }

        private void ProjectAndSkinVertex(
            Vector3 spinePos,
            float backSign,
            out Vector3 outBindPos,
            out Vector3 outBindNormal,
            out BoneWeight outWeight)
        {
            // Shoot from slightly behind the back inward toward the spine, with mild radial wrap for wide edges
            Vector3 straightInSpine = new Vector3(0f, 0f, -backSign);
            Vector3 radialInSpine = new Vector3(-spinePos.x * 0.45f, 0f, -backSign).normalized;
            Vector3 dirSpine = Vector3.Lerp(straightInSpine, radialInSpine, 0.40f).normalized;

            Vector3 rayOriginSpine = spinePos - dirSpine * 0.22f;
            Vector3 rayOriginBind = spine2ToBindMesh.MultiplyPoint3x4(rayOriginSpine);
            Vector3 rayEndBind = spine2ToBindMesh.MultiplyPoint3x4(rayOriginSpine + dirSpine * 0.65f);
            Vector3 rayVecBind = rayEndBind - rayOriginBind;
            float maxRayDist = rayVecBind.magnitude;
            Vector3 rayDirBind = maxRayDist > 1e-6f ? (rayVecBind / maxRayDist) : Vector3.forward;

            float minRayDist = 1e-5f * bindUnitScale;
            float bestT = maxRayDist;
            int hitI0 = -1, hitI1 = -1, hitI2 = -1;
            float hitU = 0f, hitV = 0f;
            Vector3 hitFaceNormal = -rayDirBind;

            for (int t = 0; t < torsoTriangles.Length; t += 3)
            {
                int i0 = torsoTriangles[t];
                int i1 = torsoTriangles[t + 1];
                int i2 = torsoTriangles[t + 2];

                Vector3 v0 = jerseyVerts[i0];
                Vector3 v1 = jerseyVerts[i1];
                Vector3 v2 = jerseyVerts[i2];

                if (RayTriangleIntersect(rayOriginBind, rayDirBind, v0, v1, v2, out float dist, out float u, out float v))
                {
                    if (dist > minRayDist && dist < bestT)
                    {
                        Vector3 fn = Vector3.Cross(v1 - v0, v2 - v0);
                        if (fn.sqrMagnitude < 1e-10f) continue;
                        fn.Normalize();

                        // Prefer outward-facing back triangles (pointing toward the ray origin)
                        if (Vector3.Dot(fn, rayDirBind) > 0f) fn = -fn;

                        bestT = dist;
                        hitI0 = i0;
                        hitI1 = i1;
                        hitI2 = i2;
                        hitU = u;
                        hitV = v;
                        hitFaceNormal = fn;
                    }
                }
            }

            if (hitI0 >= 0)
            {
                float w = 1f - hitU - hitV;
                Vector3 surfacePos = jerseyVerts[hitI0] * w + jerseyVerts[hitI1] * hitU + jerseyVerts[hitI2] * hitV;

                Vector3 outwardNormal = hitFaceNormal;
                if (jerseyNormals != null && jerseyNormals.Length == jerseyVerts.Length)
                {
                    Vector3 smoothN = (jerseyNormals[hitI0] * w + jerseyNormals[hitI1] * hitU + jerseyNormals[hitI2] * hitV);
                    if (smoothN.sqrMagnitude > 1e-6f)
                    {
                        smoothN.Normalize();
                        if (Vector3.Dot(smoothN, hitFaceNormal) < 0f) smoothN = -smoothN;
                        outwardNormal = Vector3.Lerp(hitFaceNormal, smoothN, 0.35f).normalized;
                    }
                }

                // Scale offset into bind-pose mesh units in case FBX has non-1.0 armature scale
                float bindUnitScale = spine2ToBindMesh.MultiplyVector(Vector3.forward).magnitude;
                float offsetDist = SurfaceNormalOffset * Mathf.Max(bindUnitScale, 0.01f);

                outBindPos = surfacePos + outwardNormal * offsetDist;
                outBindNormal = outwardNormal;
                outWeight = BlendBoneWeights(jerseyWeights[hitI0], w, jerseyWeights[hitI1], hitU, jerseyWeights[hitI2], hitV);
                return;
            }

            // Safety fallback: snap to nearest torso vertex if an extreme corner misses
            Vector3 fallbackBind = spine2ToBindMesh.MultiplyPoint3x4(spinePos);
            int nearestIdx = torsoTriangles[0];
            float nearestSq = float.MaxValue;
            for (int t = 0; t < torsoTriangles.Length; t++)
            {
                int idx = torsoTriangles[t];
                float dSq = (jerseyVerts[idx] - fallbackBind).sqrMagnitude;
                if (dSq < nearestSq)
                {
                    nearestSq = dSq;
                    nearestIdx = idx;
                }
            }

            Vector3 n = (jerseyNormals != null && jerseyNormals.Length == jerseyVerts.Length && jerseyNormals[nearestIdx].sqrMagnitude > 1e-5f)
                ? jerseyNormals[nearestIdx].normalized
                : -rayDirBind;
            if (Vector3.Dot(n, -rayDirBind) < 0f) n = -n;

            float unitScale = spine2ToBindMesh.MultiplyVector(Vector3.forward).magnitude;
            outBindPos = jerseyVerts[nearestIdx] + n * (SurfaceNormalOffset * Mathf.Max(unitScale, 0.01f));
            outBindNormal = n;
            outWeight = jerseyWeights[nearestIdx];
        }

        private static bool RayTriangleIntersect(
            Vector3 origin, Vector3 dir,
            Vector3 v0, Vector3 v1, Vector3 v2,
            out float t, out float u, out float v)
        {
            t = 0f; u = 0f; v = 0f;
            Vector3 e1 = v1 - v0;
            Vector3 e2 = v2 - v0;
            Vector3 pvec = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, pvec);
            if (Mathf.Abs(det) < 1e-7f) return false;

            float invDet = 1f / det;
            Vector3 tvec = origin - v0;
            u = Vector3.Dot(tvec, pvec) * invDet;
            if (u < -0.0001f || u > 1.0001f) return false;

            Vector3 qvec = Vector3.Cross(tvec, e1);
            v = Vector3.Dot(dir, qvec) * invDet;
            if (v < -0.0001f || u + v > 1.0001f) return false;

            t = Vector3.Dot(e2, qvec) * invDet;
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
            if (u + v > 1f)
            {
                float s = u + v;
                u /= s;
                v /= s;
            }
            return t > 0f;
        }

        private static BoneWeight BlendBoneWeights(
            BoneWeight b0, float w0,
            BoneWeight b1, float w1,
            BoneWeight b2, float w2)
        {
            Dictionary<int, float> acc = new Dictionary<int, float>(8);
            AccumulateWeight(acc, b0, w0);
            AccumulateWeight(acc, b1, w1);
            AccumulateWeight(acc, b2, w2);

            List<KeyValuePair<int, float>> sorted = new List<KeyValuePair<int, float>>(acc);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));

            BoneWeight result = new BoneWeight();
            float sum = 0f;
            int count = Mathf.Min(4, sorted.Count);
            for (int i = 0; i < count; i++) sum += sorted[i].Value;
            if (sum <= 1e-6f) return b0;

            if (count > 0) { result.boneIndex0 = sorted[0].Key; result.weight0 = sorted[0].Value / sum; }
            if (count > 1) { result.boneIndex1 = sorted[1].Key; result.weight1 = sorted[1].Value / sum; }
            if (count > 2) { result.boneIndex2 = sorted[2].Key; result.weight2 = sorted[2].Value / sum; }
            if (count > 3) { result.boneIndex3 = sorted[3].Key; result.weight3 = sorted[3].Value / sum; }
            return result;
        }

        private static void AccumulateWeight(Dictionary<int, float> acc, BoneWeight bw, float factor)
        {
            if (factor <= 1e-5f) return;
            AddBone(acc, bw.boneIndex0, bw.weight0 * factor);
            AddBone(acc, bw.boneIndex1, bw.weight1 * factor);
            AddBone(acc, bw.boneIndex2, bw.weight2 * factor);
            AddBone(acc, bw.boneIndex3, bw.weight3 * factor);
        }

        private static void AddBone(Dictionary<int, float> acc, int boneIdx, float weight)
        {
            if (weight <= 1e-5f) return;
            if (acc.TryGetValue(boneIdx, out float existing)) acc[boneIdx] = existing + weight;
            else acc[boneIdx] = weight;
        }

        private static Matrix4x4 GetLocalMatrixRelativeTo(Transform target, Transform ancestor)
        {
            Matrix4x4 m = Matrix4x4.identity;
            Transform cur = target;
            while (cur != null && cur != ancestor)
            {
                m = Matrix4x4.TRS(cur.localPosition, cur.localRotation, cur.localScale) * m;
                cur = cur.parent;
            }
            return m;
        }

        private static bool ColorsEqual(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        void OnDestroy()
        {
            ClearPlates();
        }
    }
}