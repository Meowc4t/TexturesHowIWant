using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Meowcat.TexturesHowIWant.Patches;
using UnityEngine;

namespace Meowcat.TexturesHowIWant
{
    [BepInPlugin("Meowcat.TexturesHowIWant", "TexturesHowIWant", "1.0.1")]
    public class Plugin : BaseUnityPlugin
    {
        public static ManualLogSource LogSource = null!;
        internal static ConfigEntry<bool> EnableHighWeaponsAndGear = null!;
        internal static ConfigEntry<bool> EnableNegativeMipBias = null!;
        internal static ConfigEntry<int> MipStreamingBudgetMB = null!;
        internal static ConfigEntry<int> AsyncUploadBufferMB = null!;
        internal static ConfigEntry<bool> IncludeOtherPlayersAndBots = null!;
        internal static ConfigEntry<bool> EnableLogging = null!;
        internal static ConfigEntry<bool> EnableDebugLogging = null!;

        private static readonly HashSet<int> ProcessedTextureIds = new();
        private static readonly List<string> TextureProps = new();
        private static float _lastAppliedBudget = -1f;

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
                "Keeps weapons, attachments, hands/clothing, and rig/armor textures at full High resolution (requires Mip Streaming ON for non-readable bundles, or readable textures)."
            );

            EnableNegativeMipBias = Config.Bind(
                "General",
                "Negative Mip Bias (DLSS Sharpness)",
                false,
                "Applies a negative LOD bias (-1.0) to promoted weapon and gear textures so DLSS/upscalers and Medium/Low settings sample sharper mip levels."
            );

            MipStreamingBudgetMB = Config.Bind(
                "General",
                "Mip Streaming Budget (MB)",
                2560,
                new ConfigDescription(
                    "Overrides Tarkov's default 1024 MB Mip Streaming budget when Mip Streaming is ON to prevent blurry world/UI pop-in while keeping VRAM below High. Set to 0 to keep Tarkov's default.",
                    new AcceptableValueRange<int>(0, 8192)
                )
            );

            AsyncUploadBufferMB = Config.Bind(
                "General",
                "Async Upload Buffer (MB)",
                64,
                new ConfigDescription(
                    "Increases Unity's texture streaming ring buffer size (MB) to reduce texture pop-in and upload hitches when Mip Streaming is ON. Set to 0 to keep Tarkov's default.",
                    new AcceptableValueRange<int>(0, 512)
                )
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
                false,
                "Logs every individual texture name and resolution promoted to High res (including bots if enabled)."
            );

            MipStreamingBudgetMB.SettingChanged += (_, _) =>
            {
                _lastAppliedBudget = -1f;
                ApplyMipStreamingBudget();
            };

            AsyncUploadBufferMB.SettingChanged += (_, _) =>
            {
                _lastAppliedBudget = -1f;
                ApplyMipStreamingBudget();
            };

            ApplyMipStreamingBudget();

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
            _lastAppliedBudget = -1f;
        }

        internal static void ClearCache()
        {
            ProcessedTextureIds.Clear();
            _lastAppliedBudget = -1f;
        }

        internal static void ApplyMipStreamingBudget()
        {
            int budget = MipStreamingBudgetMB.Value;
            int uploadBuffer = AsyncUploadBufferMB.Value;

            if (uploadBuffer > 0 && QualitySettings.asyncUploadBufferSize != uploadBuffer)
            {
                int prevBuffer = QualitySettings.asyncUploadBufferSize;
                QualitySettings.asyncUploadBufferSize = uploadBuffer;
                QualitySettings.asyncUploadTimeSlice = 4;
                QualitySettings.asyncUploadPersistentBuffer = true;

                if (EnableLogging.Value || EnableDebugLogging.Value)
                {
                    LogSource.LogInfo(
                        $"[MipStreaming] Updated asyncUploadBufferSize: {prevBuffer} MB -> {QualitySettings.asyncUploadBufferSize} MB (timeSlice={QualitySettings.asyncUploadTimeSlice}ms)"
                    );
                }
            }

            if (budget > 0 && QualitySettings.streamingMipmapsActive)
            {
                float currentBudget = QualitySettings.streamingMipmapsMemoryBudget;
                if (!Mathf.Approximately(currentBudget, budget))
                {
                    QualitySettings.streamingMipmapsMemoryBudget = budget;
                    Texture.streamingTextureDiscardUnusedMips = false;

                    if ((EnableLogging.Value || EnableDebugLogging.Value) && !Mathf.Approximately(_lastAppliedBudget, budget))
                    {
                        _lastAppliedBudget = budget;
                        LogSource.LogInfo(
                            $"[MipStreaming] Updated streamingMipmapsMemoryBudget: {currentBudget:F0} MB -> {QualitySettings.streamingMipmapsMemoryBudget:F0} MB (discardUnusedMips={Texture.streamingTextureDiscardUnusedMips})"
                        );
                    }
                }
            }
        }

        internal static int PromoteHierarchyTextures(GameObject root, string sourceLabel)
        {
            if (root == null || !EnableHighWeaponsAndGear.Value) return 0;

            ApplyMipStreamingBudget();

            int promoted = 0;
            bool dumpNames = EnableDebugLogging.Value;
            bool applyNegativeBias = EnableNegativeMipBias.Value;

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
                            if (tex2d.isReadable)
                            {
                                tex2d.ignoreMipmapLimit = true;
                            }

                            tex2d.minimumMipmapLevel = 0;
                            tex2d.requestedMipmapLevel = 0;

                            if (applyNegativeBias && tex2d.mipMapBias > -1.0f)
                            {
                                tex2d.mipMapBias = -1.0f;
                            }
                            promoted++;

                            if (dumpNames)
                            {
                                LogSource.LogInfo(
                                    $"  [{sourceLabel}] Promoted: {tex2d.name} ({tex2d.width}x{tex2d.height}) " +
                                    $"[readable={tex2d.isReadable}, ignoreLimit={tex2d.ignoreMipmapLimit}, activeLimit={tex2d.activeMipmapLimit}, minMip={tex2d.minimumMipmapLevel}, reqMip={tex2d.requestedMipmapLevel}, bias={tex2d.mipMapBias:F1}, globalLimit={QualitySettings.globalTextureMipmapLimit}]"
                                );
                            }
                        }
                    }
                }
            }

            return promoted;
        }
    }
}
