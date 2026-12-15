using System.IO;
using UnityEngine;
using Newtonsoft.Json;

namespace SkaterMod
{
    internal static class ModConfigManager
    {
        public static readonly string ModBaseDirectory = Path.Combine(
            Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
            "config",
            "SkaterMod"
        );

        public static readonly string LogosDirectory = Path.Combine(ModBaseDirectory, "Logos");
        public static readonly string ReskinLogoCacheDirectory = Path.Combine(LogosDirectory, "_reskin_cache");
        public static readonly string LocalReskinPacksDirectory = Path.Combine(ModBaseDirectory, "ReskinPacks");

        public static ModConfig Config { get; private set; }
        private static readonly string configPath = Path.Combine(ModBaseDirectory, "SkaterMod.json");

        public static void EnsureDirectories()
        {
            try
            {
                Directory.CreateDirectory(ModBaseDirectory);
                Directory.CreateDirectory(LogosDirectory);
                Directory.CreateDirectory(ReskinLogoCacheDirectory);
            }
            catch (System.Exception e)
            {
                ModLogger.Log($"Failed to create config directories: {e.Message}");
            }
        }

        public static void LoadConfig()
        {
            EnsureDirectories();
            try
            {
                if (File.Exists(configPath))
                {
                    string json = File.ReadAllText(configPath);
                    Config = JsonConvert.DeserializeObject<ModConfig>(json) ?? new ModConfig();
                    Config.EnsureDefaults();
                    ModLogger.Log($"Configuration loaded successfully from: {configPath}");
                }
                else
                {
                    Config = new ModConfig();
                    Config.EnsureDefaults();
                    ModLogger.Log("No config file found. Creating a default one.");
                    SaveConfig();
                }
            }
            catch (System.Exception e)
            {
                ModLogger.Log($"Error loading config, creating a default. Error: {e.Message}");
                Config = new ModConfig();
                Config.EnsureDefaults();
                SaveConfig();
            }
        }

        public static void SaveConfig()
        {
            try
            {
                EnsureDirectories();
                string json = JsonConvert.SerializeObject(Config, Formatting.Indented);
                File.WriteAllText(configPath, json);
            }
            catch (System.Exception e)
            {
                ModLogger.Log($"Error saving config: {e.Message}");
            }
        }
    }
}