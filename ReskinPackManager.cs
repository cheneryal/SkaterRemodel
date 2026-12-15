using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace SkaterMod
{
    public class ReskinPackManifest
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("unique-id")] public string UniqueId { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("pack-format")] public int PackFormat { get; set; }
        [JsonProperty("workshop-id")] public string WorkshopId { get; set; }
        [JsonProperty("reskins")] public List<ReskinEntry> Reskins { get; set; } = new List<ReskinEntry>();

        [JsonIgnore] public string RootDirectory { get; set; }

        public List<ReskinEntry> GetByType(string type)
        {
            if (Reskins == null) return new List<ReskinEntry>();
            return Reskins.Where(r => r != null && string.Equals(r.Type, type, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    public class ReskinEntry
    {
        [JsonProperty("type")] public string Type { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("path")] public string Path { get; set; }

        public string ResolveFullPath(string packRoot)
        {
            if (string.IsNullOrEmpty(packRoot) || string.IsNullOrEmpty(Path)) return null;
            string normalized = Path.Replace('/', System.IO.Path.DirectorySeparatorChar)
                                    .Replace('\\', System.IO.Path.DirectorySeparatorChar);
            return System.IO.Path.Combine(packRoot, normalized);
        }
    }

    public struct LogoFileInfo
    {
        public string DisplayName;
        public string ConfigPath; // Relative to LogosDirectory when inside it, else full path
        public string FullPath;
        public bool IsReskinExtracted;
    }

    internal static class ReskinPackManager
    {
        private const string PuckSteamAppId = "2994020";

        public static List<ReskinPackManifest> DiscoveredPacks { get; private set; } = new List<ReskinPackManifest>();

        public static string GetWorkshopContentPath()
        {
            // Application.dataPath = <SteamLibrary>/steamapps/common/Puck/Puck_Data
            try
            {
                string steamapps = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
                string workshopDir = Path.Combine(steamapps, "workshop", "content", PuckSteamAppId);
                if (Directory.Exists(workshopDir)) return workshopDir;
            }
            catch { }

            return null;
        }

        public static List<ReskinPackManifest> ScanAllPacks()
        {
            var results = new List<ReskinPackManifest>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var searchRoots = new List<string>();
            string workshopRoot = GetWorkshopContentPath();
            if (!string.IsNullOrEmpty(workshopRoot)) searchRoots.Add(workshopRoot);

            string puckRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            searchRoots.Add(Path.Combine(puckRoot, "reskinpacks"));
            searchRoots.Add(ModConfigManager.LocalReskinPacksDirectory);

            foreach (string root in searchRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        if (!seenDirs.Add(dir)) continue;

                        string manifestPath = Path.Combine(dir, "reskinpack.json");
                        if (!File.Exists(manifestPath)) continue;

                        TryLoadPack(manifestPath, dir, results);
                    }
                }
                catch (Exception e)
                {
                    ModLogger.Log($"[ReskinPackManager] Error scanning '{root}': {e.Message}");
                }
            }

            results.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            DiscoveredPacks = results;
            ModLogger.Log($"[ReskinPackManager] Discovered {results.Count} reskin pack(s) with player assets.");
            return results;
        }

        private static void TryLoadPack(string manifestPath, string packDir, List<ReskinPackManifest> results)
        {
            try
            {
                string json = File.ReadAllText(manifestPath);
                var manifest = JsonConvert.DeserializeObject<ReskinPackManifest>(json);
                if (manifest == null || manifest.Reskins == null || manifest.Reskins.Count == 0) return;

                bool hasPlayerContent = manifest.Reskins.Any(r =>
                    r != null && (
                        string.Equals(r.Type, "jersey_torso", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.Type, "jersey_groin", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.Type, "helmet", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.Type, "goalie_mask", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.Type, "legpad", StringComparison.OrdinalIgnoreCase)
                    ));

                if (!hasPlayerContent) return;

                manifest.RootDirectory = packDir;
                if (string.IsNullOrWhiteSpace(manifest.Name))
                    manifest.Name = Path.GetFileName(packDir);
                if (string.IsNullOrWhiteSpace(manifest.UniqueId))
                    manifest.UniqueId = Path.GetFileName(packDir);

                results.Add(manifest);
            }
            catch (Exception e)
            {
                ModLogger.Log($"[ReskinPackManager] Skipped invalid manifest '{manifestPath}': {e.Message}");
            }
        }

        public static List<LogoFileInfo> ScanLogoFiles()
        {
            ModConfigManager.EnsureDirectories();
            var list = new List<LogoFileInfo>();

            // User custom logos in config/SkaterMod/Logos/
            AddLogosFromFolder(ModConfigManager.LogosDirectory, false, list);
            // Reskin-extracted logos in config/SkaterMod/Logos/_reskin_cache/
            AddLogosFromFolder(ModConfigManager.ReskinLogoCacheDirectory, true, list);

            return list;
        }

        private static void AddLogosFromFolder(string dir, bool isCache, List<LogoFileInfo> list)
        {
            if (!Directory.Exists(dir)) return;
            try
            {
                var files = Directory.GetFiles(dir)
                    .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

                foreach (string file in files)
                {
                    string fileName = Path.GetFileName(file);
                    string rel = isCache ? Path.Combine("_reskin_cache", fileName) : fileName;
                    list.Add(new LogoFileInfo
                    {
                        DisplayName = isCache ? $"[Reskin] {Path.GetFileNameWithoutExtension(fileName)}" : Path.GetFileNameWithoutExtension(fileName),
                        ConfigPath = rel,
                        FullPath = file,
                        IsReskinExtracted = isCache
                    });
                }
            }
            catch { }
        }

        /// <summary>
        /// Attempts to find a matching pants/helmet/etc. entry by shared keywords (e.g. Home/Away/Alternate).
        /// </summary>
        public static ReskinEntry FindBestCompanionEntry(List<ReskinEntry> candidates, string referenceName)
        {
            if (candidates == null || candidates.Count == 0) return null;
            if (candidates.Count == 1 || string.IsNullOrEmpty(referenceName)) return candidates[0];

            string lowerRef = referenceName.ToLowerInvariant();
            string[] tags = { "alternate", "alt", "third", "away", "road", "home", "dark", "white", "light", "normal" };

            foreach (string tag in tags)
            {
                if (lowerRef.Contains(tag))
                {
                    var match = candidates.FirstOrDefault(c => (c.Name ?? "").ToLowerInvariant().Contains(tag));
                    if (match != null) return match;
                }
            }

            return candidates[0];
        }
    }

    /// <summary>
    /// Samples vanilla Puck UV regions from Toaster Reskin Loader PNG textures
    /// to translate jersey/pants/gear colors and auto-extract the chest crest PNG.
    /// </summary>
    internal static class ReskinTextureTranslator
    {
        public static bool TranslateAndApply(
            ReskinPackManifest pack,
            ReskinEntry jerseyEntry,
            ReskinEntry pantsEntry,
            ReskinEntry helmetEntry,
            ReskinEntry goalieMaskEntry,
            ReskinEntry legPadEntry,
            TeamAppearanceConfig target,
            bool extractChestLogo,
            bool syncSocksAndGloves,
            out string statusMessage)
        {
            statusMessage = "";
            if (pack == null || target == null)
            {
                statusMessage = "Invalid pack or target team.";
                return false;
            }

            Color primary = TeamAppearanceConfig.ParseHex(target.JerseyPrimary, Color.blue);
            Color secondary = TeamAppearanceConfig.ParseHex(target.JerseySecondary, Color.white);
            Color trim = TeamAppearanceConfig.ParseHex(target.JerseyTrim, Color.black);
            bool extractedLogo = false;

            // 1. Translate jersey_torso using vanilla Puck UV map coordinates
            if (jerseyEntry != null)
            {
                string jerseyPath = jerseyEntry.ResolveFullPath(pack.RootDirectory);
                Texture2D jerseyTex = LoadReadableTexture(jerseyPath);
                if (jerseyTex != null)
                {
                    try
                    {
                        ExtractJerseyColors(jerseyTex, out primary, out secondary, out trim);
                        target.JerseyPrimary = TeamAppearanceConfig.ToHex(primary);
                        target.JerseySecondary = TeamAppearanceConfig.ToHex(secondary);
                        target.JerseyTrim = TeamAppearanceConfig.ToHex(trim);

                        if (syncSocksAndGloves)
                        {
                            target.SocksPrimary = target.JerseyPrimary;
                            target.SocksStripe = target.JerseySecondary;
                            target.GlovesAccent = target.JerseySecondary;
                        }

                        if (extractChestLogo)
                        {
                            string safeId = SanitizeFileName($"{pack.UniqueId}_{jerseyEntry.Name}");
                            string cachedLogoRel = ExtractAndCacheChestLogo(jerseyTex, primary, safeId);
                            if (!string.IsNullOrEmpty(cachedLogoRel))
                            {
                                target.ChestLogoPath = cachedLogoRel;
                                target.ChestLogoEnabled = true;
                                target.ChestLogoScale = 1.0f;
                                target.ChestLogoOffsetY = 0.0f;
                                extractedLogo = true;
                            }
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(jerseyTex);
                    }
                }
            }

            // 2. Translate jersey_groin (hockey pants)
            if (pantsEntry != null)
            {
                string pantsPath = pantsEntry.ResolveFullPath(pack.RootDirectory);
                Texture2D pantsTex = LoadReadableTexture(pantsPath);
                if (pantsTex != null)
                {
                    try
                    {
                        ExtractPantsColors(pantsTex, out Color pantsMain, out Color pantsAccent);
                        target.Pants = TeamAppearanceConfig.ToHex(pantsMain);
                        target.PantsAccent = TeamAppearanceConfig.ToHex(pantsAccent);

                        if (syncSocksAndGloves)
                        {
                            target.GlovesPrimary = target.Pants;
                            if (ColorDistance(pantsMain, secondary) < 0.14f)
                                target.GlovesAccent = target.JerseyPrimary;
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(pantsTex);
                    }
                }
            }
            else if (jerseyEntry != null && syncSocksAndGloves)
            {
                // Coordinate gloves primary with trim/dark jersey tone when no pants texture is chosen
                target.GlovesPrimary = target.JerseyTrim;
            }

            // 3. Optional vanilla head / goalie pad texture overrides from the same pack
            target.HelmetTexturePath = helmetEntry != null ? (helmetEntry.ResolveFullPath(pack.RootDirectory) ?? "") : "";
            target.GoalieMaskTexturePath = goalieMaskEntry != null ? (goalieMaskEntry.ResolveFullPath(pack.RootDirectory) ?? "") : "";
            target.LegPadTexturePath = legPadEntry != null ? (legPadEntry.ResolveFullPath(pack.RootDirectory) ?? "") : "";

            // If no jersey was selected but a helmet was selected, still sample helmet accent
            if (jerseyEntry == null && helmetEntry != null)
            {
                Texture2D helmetTex = LoadReadableTexture(target.HelmetTexturePath);
                if (helmetTex != null)
                {
                    try
                    {
                        Color helmetDom = SampleDominantColor(helmetTex, 0.05f, 0.95f, 0.05f, 0.95f, null);
                        target.GlovesPrimary = TeamAppearanceConfig.ToHex(helmetDom);
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(helmetTex);
                    }
                }
            }

            string appliedLabel = jerseyEntry?.Name ?? pantsEntry?.Name ?? pack.Name;
            target.AppliedReskinName = $"{pack.Name} — {appliedLabel}";
            target.Sanitize();

            statusMessage = extractedLogo
                ? $"Applied '{appliedLabel}' + extracted chest crest!"
                : $"Applied '{appliedLabel}' colors!";
            return true;
        }

        private static Texture2D LoadReadableTexture(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath)) return null;
            try
            {
                byte[] bytes = File.ReadAllBytes(fullPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes, false))
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                return tex;
            }
            catch (Exception e)
            {
                ModLogger.Log($"[ReskinTranslator] Failed reading '{fullPath}': {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Uses the exact vanilla Puck jersey_torso UV regions (yTop = 0 at top, 1 at bottom):
        /// - Back main body:       u [0.66, 0.97], yTop [0.165, 0.275]
        /// - Chest outer flanks:   u [0.145, 0.195] & [0.435, 0.485], yTop [0.165, 0.270]
        /// - Shoulders / Yoke:     u [0.038, 0.095], [0.538, 0.595], yTop [0.102, 0.145]
        ///                         & Torso Top u [0.195, 0.270], [0.365, 0.440], yTop [0.020, 0.075]
        /// - Collar / Upper Trim:  u [0.200, 0.430], yTop [0.102, 0.118]
        /// - Lower Waist Stripes:  u [0.150, 0.480] & [0.650, 0.980], yTop [0.288, 0.352]
        /// </summary>
        private static void ExtractJerseyColors(Texture2D tex, out Color primary, out Color secondary, out Color trim)
        {
            // 1. Primary: Back fabric + chest flanks (avoids center logo & nameplate)
            var primaryBuckets = new Dictionary<int, Bucket>();
            AccumulateRegion(tex, 0.66f, 0.97f, 0.165f, 0.275f, 2f, primaryBuckets);
            AccumulateRegion(tex, 0.145f, 0.195f, 0.165f, 0.270f, 1f, primaryBuckets);
            AccumulateRegion(tex, 0.435f, 0.485f, 0.165f, 0.270f, 1f, primaryBuckets);
            primary = PickTopBucket(primaryBuckets, Color.blue);

            // 2. Secondary: Yoke, shoulders, upper chest band, and lower waist stripes (excluding Primary)
            var secondaryBuckets = new Dictionary<int, Bucket>();
            AccumulateRegion(tex, 0.038f, 0.095f, 0.102f, 0.145f, 1.5f, secondaryBuckets); // Right shoulder
            AccumulateRegion(tex, 0.538f, 0.595f, 0.102f, 0.145f, 1.5f, secondaryBuckets); // Left shoulder
            AccumulateRegion(tex, 0.195f, 0.270f, 0.020f, 0.075f, 1.4f, secondaryBuckets); // Torso top right
            AccumulateRegion(tex, 0.365f, 0.440f, 0.020f, 0.075f, 1.4f, secondaryBuckets); // Torso top left
            AccumulateRegion(tex, 0.150f, 0.480f, 0.120f, 0.148f, 1.2f, secondaryBuckets); // Chest upper bottom
            AccumulateRegion(tex, 0.150f, 0.480f, 0.288f, 0.352f, 1.6f, secondaryBuckets); // Front lower stripes
            AccumulateRegion(tex, 0.650f, 0.980f, 0.288f, 0.352f, 1.6f, secondaryBuckets); // Back lower stripes

            Color fallbackSecondary = (Luminance(primary) > 0.65f)
                ? new Color(0.12f, 0.14f, 0.18f)
                : new Color(0.95f, 0.95f, 0.96f);

            secondary = PickTopDistinctBucket(secondaryBuckets, new[] { primary }, 0.13f, fallbackSecondary);

            // 3. Trim: Collar band + lower waist accent (prefer a 3rd distinct color if the jersey has one)
            var trimBuckets = new Dictionary<int, Bucket>();
            AccumulateRegion(tex, 0.200f, 0.430f, 0.102f, 0.118f, 2.2f, trimBuckets); // Chest upper top / collar
            AccumulateRegion(tex, 0.200f, 0.430f, 0.082f, 0.098f, 1.5f, trimBuckets); // Torso top back
            AccumulateRegion(tex, 0.150f, 0.480f, 0.288f, 0.352f, 1.0f, trimBuckets); // Front hem accent
            AccumulateRegion(tex, 0.650f, 0.980f, 0.288f, 0.352f, 1.0f, trimBuckets); // Back hem accent

            Color defaultTrim = Color.Lerp(primary, Color.black, 0.35f);
            Color thirdColor = PickTopDistinctBucket(trimBuckets, new[] { primary, secondary }, 0.14f, Color.clear);
            if (thirdColor.a > 0.5f)
            {
                trim = thirdColor;
            }
            else
            {
                Color collarDom = PickTopBucket(trimBuckets, defaultTrim);
                trim = ColorDistance(collarDom, primary) > 0.08f ? collarDom : defaultTrim;
            }
        }

        private static void ExtractPantsColors(Texture2D tex, out Color pantsMain, out Color pantsAccent)
        {
            var buckets = new Dictionary<int, Bucket>();
            AccumulateRegion(tex, 0.05f, 0.95f, 0.05f, 0.95f, 1f, buckets);

            pantsMain = PickTopBucket(buckets, new Color(0.10f, 0.11f, 0.14f));
            Color fallbackAccent = Luminance(pantsMain) > 0.6f ? new Color(0.12f, 0.13f, 0.16f) : new Color(0.95f, 0.95f, 0.95f);
            pantsAccent = PickTopDistinctBucket(buckets, new[] { pantsMain }, 0.15f, fallbackAccent);
        }

        /// <summary>
        /// Crops the vanilla front chest UV box (u: 0.155..0.475, yTop: 0.152..0.282),
        /// removes the jersey background via edge-seeded BFS flood-fill with soft edge feathering,
        /// tightly crops the crest, and saves it to the local logo cache.
        /// </summary>
        private static string ExtractAndCacheChestLogo(Texture2D jerseyTex, Color primaryJerseyColor, string safeId)
        {
            int w = jerseyTex.width;
            int h = jerseyTex.height;

            int xMin = Mathf.Clamp(Mathf.RoundToInt(0.155f * w), 0, w - 1);
            int xMax = Mathf.Clamp(Mathf.RoundToInt(0.475f * w), xMin + 1, w);
            // Unity y=0 is bottom, so yTop maps to yUnity = (1 - yTop) * h
            int yMin = Mathf.Clamp(Mathf.RoundToInt((1f - 0.282f) * h), 0, h - 1);
            int yMax = Mathf.Clamp(Mathf.RoundToInt((1f - 0.152f) * h), yMin + 1, h);

            int cw = xMax - xMin;
            int ch = yMax - yMin;
            if (cw < 16 || ch < 16) return null;

            Color[] pixels = jerseyTex.GetPixels(xMin, yMin, cw, ch);

            // Estimate local chest fabric color from the outer 3px border of the chest crop
            var borderBuckets = new Dictionary<int, Bucket>();
            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    if (x < 3 || x >= cw - 3 || y < 3 || y >= ch - 3)
                    {
                        Color p = pixels[y * cw + x];
                        if (p.a > 0.5f) AddToBuckets(borderBuckets, p, 1f);
                    }
                }
            }
            Color bgColor = PickTopBucket(borderBuckets, primaryJerseyColor);

            // BFS flood-fill from edges to remove outer fabric without punching holes inside the crest
            bool[] isBackground = new bool[cw * ch];
            var queue = new Queue<int>(cw * 4);
            const float bgSeedThreshold = 0.14f;
            const float bgGrowThreshold = 0.15f;
            const float neighborDeltaThreshold = 0.085f;

            void TrySeed(int idx)
            {
                if (isBackground[idx]) return;
                Color p = pixels[idx];
                if (p.a < 0.15f || ColorDistance(p, bgColor) <= bgSeedThreshold)
                {
                    isBackground[idx] = true;
                    queue.Enqueue(idx);
                }
            }

            for (int x = 0; x < cw; x++)
            {
                TrySeed(x);
                TrySeed((ch - 1) * cw + x);
            }
            for (int y = 0; y < ch; y++)
            {
                TrySeed(y * cw);
                TrySeed(y * cw + (cw - 1));
            }

            int[] dx = { -1, 1, 0, 0 };
            int[] dy = { 0, 0, -1, 1 };

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int cx = cur % cw;
                int cy = cur / cw;
                Color curCol = pixels[cur];

                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dx[d];
                    int ny = cy + dy[d];
                    if (nx < 0 || nx >= cw || ny < 0 || ny >= ch) continue;
                    int nIdx = ny * cw + nx;
                    if (isBackground[nIdx]) continue;

                    Color np = pixels[nIdx];
                    if (np.a < 0.15f ||
                        ColorDistance(np, bgColor) <= bgGrowThreshold ||
                        (ColorDistance(np, bgColor) <= 0.22f && ColorDistance(np, curCol) <= neighborDeltaThreshold))
                    {
                        isBackground[nIdx] = true;
                        queue.Enqueue(nIdx);
                    }
                }
            }

            // Compute foreground alpha + tight bounding box
            int fgCount = 0;
            int minFgX = cw, maxFgX = -1, minFgY = ch, maxFgY = -1;

            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    int idx = y * cw + x;
                    if (isBackground[idx])
                    {
                        pixels[idx].a = 0f;
                        continue;
                    }

                    // Soft anti-alias feather on pixels directly touching background
                    bool touchesBg = false;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + dx[d], ny = y + dy[d];
                        if (nx >= 0 && nx < cw && ny >= 0 && ny < ch && isBackground[ny * cw + nx])
                        {
                            touchesBg = true;
                            break;
                        }
                    }

                    if (touchesBg)
                    {
                        float dist = ColorDistance(pixels[idx], bgColor);
                        float softAlpha = Mathf.Clamp01((dist - bgGrowThreshold * 0.7f) / 0.14f);
                        pixels[idx].a *= softAlpha;
                    }

                    if (pixels[idx].a > 0.08f)
                    {
                        fgCount++;
                        if (x < minFgX) minFgX = x;
                        if (x > maxFgX) maxFgX = x;
                        if (y < minFgY) minFgY = y;
                        if (y > maxFgY) maxFgY = y;
                    }
                }
            }

            float coverage = (float)fgCount / (cw * ch);
            // Skip blank chests (< 0.5%) or un-segmented solid patterns (> 92%)
            if (coverage < 0.005f || coverage > 0.92f || maxFgX <= minFgX || maxFgY <= minFgY)
                return null;

            const int pad = 4;
            int outW = (maxFgX - minFgX + 1) + pad * 2;
            int outH = (maxFgY - minFgY + 1) + pad * 2;
            Color[] outPixels = new Color[outW * outH]; // defaults to transparent black

            for (int y = minFgY; y <= maxFgY; y++)
            {
                for (int x = minFgX; x <= maxFgX; x++)
                {
                    int ox = (x - minFgX) + pad;
                    int oy = (y - minFgY) + pad;
                    outPixels[oy * outW + ox] = pixels[y * cw + x];
                }
            }

            Texture2D logoTex = new Texture2D(outW, outH, TextureFormat.RGBA32, false);
            try
            {
                logoTex.SetPixels(outPixels);
                logoTex.Apply(false, false);

                ModConfigManager.EnsureDirectories();
                string fileName = $"{safeId}.png";
                string fullOutPath = Path.Combine(ModConfigManager.ReskinLogoCacheDirectory, fileName);
                File.WriteAllBytes(fullOutPath, logoTex.EncodeToPNG());
                return Path.Combine("_reskin_cache", fileName);
            }
            catch (Exception e)
            {
                ModLogger.Log($"[ReskinTranslator] Failed saving extracted logo: {e.Message}");
                return null;
            }
            finally
            {
                UnityEngine.Object.Destroy(logoTex);
            }
        }

        private class Bucket
        {
            public float Weight;
            public float R, G, B;
            public Color Average => Weight > 0f ? new Color(R / Weight, G / Weight, B / Weight, 1f) : Color.white;
        }

        private static void AccumulateRegion(
            Texture2D tex,
            float uMin, float uMax,
            float yTopMin, float yTopMax,
            float weight,
            Dictionary<int, Bucket> buckets)
        {
            const int stepsX = 24;
            const int stepsY = 16;

            for (int iy = 0; iy < stepsY; iy++)
            {
                float yTop = Mathf.Lerp(yTopMin, yTopMax, (iy + 0.5f) / stepsY);
                float v = 1f - yTop; // Unity bottom-up V

                for (int ix = 0; ix < stepsX; ix++)
                {
                    float u = Mathf.Lerp(uMin, uMax, (ix + 0.5f) / stepsX);
                    Color c = tex.GetPixelBilinear(u, v);
                    if (c.a < 0.5f) continue;
                    AddToBuckets(buckets, c, weight);
                }
            }
        }

        private static Color SampleDominantColor(
            Texture2D tex, float uMin, float uMax, float yTopMin, float yTopMax, Color? fallback)
        {
            var buckets = new Dictionary<int, Bucket>();
            AccumulateRegion(tex, uMin, uMax, yTopMin, yTopMax, 1f, buckets);
            return PickTopBucket(buckets, fallback ?? Color.gray);
        }

        private static void AddToBuckets(Dictionary<int, Bucket> buckets, Color c, float weight)
        {
            // Quantize into 24 bins per channel to merge shading/compression variance cleanly
            int qr = Mathf.Clamp(Mathf.FloorToInt(c.r * 23.99f), 0, 23);
            int qg = Mathf.Clamp(Mathf.FloorToInt(c.g * 23.99f), 0, 23);
            int qb = Mathf.Clamp(Mathf.FloorToInt(c.b * 23.99f), 0, 23);
            int key = (qr << 10) | (qg << 5) | qb;

            if (!buckets.TryGetValue(key, out Bucket b))
            {
                b = new Bucket();
                buckets[key] = b;
            }
            b.Weight += weight;
            b.R += c.r * weight;
            b.G += c.g * weight;
            b.B += c.b * weight;
        }

        private static Color PickTopBucket(Dictionary<int, Bucket> buckets, Color fallback)
        {
            Bucket best = null;
            foreach (var b in buckets.Values)
            {
                if (best == null || b.Weight > best.Weight) best = b;
            }
            return best != null ? best.Average : fallback;
        }

        private static Color PickTopDistinctBucket(
            Dictionary<int, Bucket> buckets,
            Color[] excluded,
            float minDistance,
            Color fallback)
        {
            Bucket best = null;
            foreach (var b in buckets.Values)
            {
                Color avg = b.Average;
                bool tooClose = false;
                foreach (Color ex in excluded)
                {
                    if (ColorDistance(avg, ex) < minDistance)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;
                if (best == null || b.Weight > best.Weight) best = b;
            }
            return best != null ? best.Average : fallback;
        }

        private static float ColorDistance(Color a, Color b)
        {
            // Perceptually weighted sRGB distance
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            return Mathf.Sqrt(0.299f * dr * dr + 0.587f * dg * dg + 0.114f * db * db);
        }

        private static float Luminance(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        private static string SanitizeFileName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "reskin_logo";
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = raw.Select(ch => invalid.Contains(ch) || ch == ' ' ? '_' : ch).ToArray();
            string cleaned = new string(chars);
            return cleaned.Length > 64 ? cleaned.Substring(0, 64) : cleaned;
        }
    }
}