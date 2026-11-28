using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Meowcat.TexturesHowIWant.Patches;
using UnityEngine;

namespace Meowcat.TexturesHowIWant
{
    [BepInPlugin("Meowcat.TexturesHowIWant", "TexturesHowIWant", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        public static ManualLogSource LogSource = null!;
        internal static ConfigEntry<bool> EnableHighWeaponsAndGear = null!;
        internal static ConfigEntry<bool> IncludeOtherPlayersAndBots = null!;
        internal static ConfigEntry<bool> EnableLogging = null!;
        internal static ConfigEntry<bool> EnableDebugLogging = null!;

        private static readonly HashSet<int> ProcessedTextureIds = new();
        private static readonly List<string> TextureProps = new();

        private PooledItemPrefabPatch _pooledItemPrefabPatch = null!;
        private PlayerBodyInitPatch _playerBodyInitPatch = null!;

        private void Awake()
        {
            LogSource = Logger;
            LogSource.LogInfo("TexturesHowIWant loaded!");

            EnableHighWeaponsAndGear = Config.Bind(
                "General",
                "Force High Resolution Weapons & Gear",
                true,
                "Keeps weapons, attachments, hands/clothing, and rig/armor textures at full High resolution even when global Texture Quality is set to Medium."
            );

            IncludeOtherPlayersAndBots = Config.Bind(
                "General",
                "Include Other PMCs & Bots",
                true,
                "Also keeps character heads, clothing, and hands sharp on other PMCs and bots (pooled weapons and gear are always promoted globally)."
            );

            EnableLogging = Config.Bind(
                "Logging",
                "Enable Logging",
                true,
                "Logs lightweight summary counts of promoted weapon, player, and bot textures to LogOutput.log."
            );

            EnableDebugLogging = Config.Bind(
                "Logging",
                "Enable Debug Logging",
                true,
                "Logs every individual texture name and resolution promoted to High res (including bots if enabled)."
            );

            _playerBodyInitPatch = new PlayerBodyInitPatch();
            _playerBodyInitPatch.Enable();
            _pooledItemPrefabPatch = new PooledItemPrefabPatch();
            _pooledItemPrefabPatch.Enable();
        }

        private void OnDestroy()
        {
            _pooledItemPrefabPatch?.Disable();
            _playerBodyInitPatch?.Disable();
            ProcessedTextureIds.Clear();
        }

        internal static void ClearCache() => ProcessedTextureIds.Clear();

        internal static int PromoteHierarchyTextures(GameObject root, string sourceLabel)
        {
            if (root == null || !EnableHighWeaponsAndGear.Value) return 0;

            int promoted = 0;
            bool dumpNames = EnableDebugLogging.Value;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] materials = renderers[r].sharedMaterials;
                for (int m = 0; m < materials.Length; m++)
                {
                    Material mat = materials[m];
                    if (mat == null) continue;

                    TextureProps.Clear();
                    mat.GetTexturePropertyNames(TextureProps);
                    for (int p = 0; p < TextureProps.Count; p++)
                    {
                        if (mat.GetTexture(TextureProps[p]) is Texture2D tex2d &&
                            ProcessedTextureIds.Add(tex2d.GetInstanceID()))
                        {
                            tex2d.ignoreMipmapLimit = true;
                            tex2d.requestedMipmapLevel = 0;
                            promoted++;

                            if (dumpNames)
                            {
                                LogSource.LogInfo($"  [{sourceLabel}] Promoted: {tex2d.name} ({tex2d.width}x{tex2d.height})");
                            }
                        }
                    }
                }
            }

            return promoted;
        }
    }
}
