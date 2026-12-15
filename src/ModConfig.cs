using UnityEngine;

namespace SkaterMod
{
    public class TeamAppearanceConfig
    {
        public string JerseyPrimary { get; set; } = "#C81E1E";
        public string JerseySecondary { get; set; } = "#F5F5F5";
        public string JerseyTrim { get; set; } = "#1E1E1E";
        public string Pants { get; set; } = "#181A1F";
        public string PantsAccent { get; set; } = "#F5F5F5";
        public string SocksPrimary { get; set; } = "#C81E1E";
        public string SocksStripe { get; set; } = "#F5F5F5";
        public string GlovesPrimary { get; set; } = "#1A1C22";
        public string GlovesAccent { get; set; } = "#C81E1E";
        public string SkateBoot { get; set; } = "#181A1F";
        public string SkateHolder { get; set; } = "#F2F4F8";
        public string SkateBlade { get; set; } = "#D6DCE6";

        // Custom Chest Logo settings
        public bool ChestLogoEnabled { get; set; } = true;
        public string ChestLogoPath { get; set; } = "";
        public float ChestLogoScale { get; set; } = 1.0f;
        public float ChestLogoOffsetY { get; set; } = 0.0f;
        public float ChestLogoOffsetZ { get; set; } = 0.0f;

        // Optional vanilla part reskin overrides from Toaster Reskin Packs
        public string HelmetTexturePath { get; set; } = "";
        public string GoalieMaskTexturePath { get; set; } = "";
        public string LegPadTexturePath { get; set; } = "";
        public string AppliedReskinName { get; set; } = "";

        public TeamAppearanceConfig Clone()
        {
            return (TeamAppearanceConfig)MemberwiseClone();
        }

        public void Sanitize()
        {
            if (ChestLogoPath == null) ChestLogoPath = "";
            if (HelmetTexturePath == null) HelmetTexturePath = "";
            if (GoalieMaskTexturePath == null) GoalieMaskTexturePath = "";
            if (LegPadTexturePath == null) LegPadTexturePath = "";
            if (AppliedReskinName == null) AppliedReskinName = "";
            ChestLogoScale = Mathf.Clamp(ChestLogoScale <= 0f ? 1.0f : ChestLogoScale, 0.35f, 1.85f);
            ChestLogoOffsetY = Mathf.Clamp(ChestLogoOffsetY, -0.12f, 0.12f);
            ChestLogoOffsetZ = Mathf.Clamp(ChestLogoOffsetZ, -0.02f, 0.04f);
        }

        public static TeamAppearanceConfig CreateDefaultRed() => new TeamAppearanceConfig
        {
            JerseyPrimary = "#C81E1E",
            JerseySecondary = "#F5F5F5",
            JerseyTrim = "#1E1E1E",
            Pants = "#181A1F",
            PantsAccent = "#F5F5F5",
            SocksPrimary = "#C81E1E",
            SocksStripe = "#F5F5F5",
            GlovesPrimary = "#1A1C22",
            GlovesAccent = "#C81E1E",
            SkateBoot = "#181A1F",
            SkateHolder = "#F2F4F8",
            SkateBlade = "#D6DCE6"
        };

        public static TeamAppearanceConfig CreateDefaultBlue() => new TeamAppearanceConfig
        {
            JerseyPrimary = "#1554C8",
            JerseySecondary = "#F5F5F5",
            JerseyTrim = "#0C214D",
            Pants = "#161A24",
            PantsAccent = "#F5F5F5",
            SocksPrimary = "#1554C8",
            SocksStripe = "#F5F5F5",
            GlovesPrimary = "#161A24",
            GlovesAccent = "#1554C8",
            SkateBoot = "#181A1F",
            SkateHolder = "#F2F4F8",
            SkateBlade = "#D6DCE6"
        };

        public static Color ParseHex(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out Color parsed))
                return parsed;
            return fallback;
        }

        public static string ToHex(Color c)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(c);
        }
    }

    public class ModConfig
    {
        public bool ShowFirstPersonArms { get; set; } = false;
        public bool ShowFirstPersonGloves { get; set; } = false;
        public bool ShowFirstPersonTorso { get; set; } = false;
        public bool ShowFirstPersonLegs { get; set; } = false;

        public TeamAppearanceConfig RedTeam { get; set; } = TeamAppearanceConfig.CreateDefaultRed();
        public TeamAppearanceConfig BlueTeam { get; set; } = TeamAppearanceConfig.CreateDefaultBlue();

        public void EnsureDefaults()
        {
            if (RedTeam == null) RedTeam = TeamAppearanceConfig.CreateDefaultRed();
            if (BlueTeam == null) BlueTeam = TeamAppearanceConfig.CreateDefaultBlue();
            RedTeam.Sanitize();
            BlueTeam.Sanitize();
        }
    }
}