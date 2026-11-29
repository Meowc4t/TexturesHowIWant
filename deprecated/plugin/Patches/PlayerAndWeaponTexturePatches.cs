using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using UnityEngine;
using System;

namespace Meowcat.TexturesHowIWant.Patches
{
    internal class PlayerBodyInitPatch : ModulePatch
    {
        private static int _lastLocalPlayerId;

        protected override MethodBase GetTargetMethod()
        {
            return typeof(PlayerBody)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .First(m => m.Name == nameof(PlayerBody.Init) && m.GetParameters().Length >= 5);
        }

        [PatchPostfix]
        private static void Postfix(PlayerBody __instance)
        {
            if (__instance == null) return;

            Player owner = __instance.GetComponentInParent<Player>();
            bool isMenuPreview = owner == null;
            bool isLocal = owner != null && owner.IsYourPlayer;

            if (!isMenuPreview && !isLocal && !Plugin.IncludeOtherPlayersAndBots.Value)
            {
                return;
            }

            bool logSummary = Plugin.EnableLogging.Value || Plugin.EnableDebugLogging.Value;

            if (isMenuPreview)
            {
                int menuCount = Plugin.PromoteHierarchyTextures(__instance.gameObject, "MenuCharacter");
                if (logSummary && menuCount > 0)
                {
                    Plugin.LogSource.LogInfo($"[MenuCharacter] Promoted {menuCount} menu character textures to High res");
                }
                return;
            }

            if (isLocal)
            {
                int playerId = owner.GetInstanceID();
                if (_lastLocalPlayerId != playerId)
                {
                    _lastLocalPlayerId = playerId;
                    Plugin.ClearCache();
                }

                int count = Plugin.PromoteHierarchyTextures(__instance.gameObject, "LocalCharacter");
                if (logSummary && count > 0)
                {
                    Plugin.LogSource.LogInfo($"Global mip limit={QualitySettings.globalTextureMipmapLimit} | Promoted {count} local character textures to High res");
                }

                if (logSummary)
                {
                    Plugin.LogSource.LogInfo(
                        $"[MipStreaming] In-raid state: active={QualitySettings.streamingMipmapsActive}, budget={QualitySettings.streamingMipmapsMemoryBudget:F0} MB, asyncBuffer={QualitySettings.asyncUploadBufferSize} MB, discardUnused={Texture.streamingTextureDiscardUnusedMips}"
                    );
                }

                return;
            }

            int botCount = Plugin.PromoteHierarchyTextures(__instance.gameObject, "Bot/PMCCharacter");
            if (logSummary && botCount > 0)
            {
                Plugin.LogSource.LogInfo($"Promoted {botCount} PMC/bot character textures to High res");
            }
        }
    }

    internal class PooledItemPrefabPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.AssetsManager.AssetPoolObject), nameof(EFT.AssetsManager.AssetPoolObject.OnGetFromPool));
        }

        [PatchPostfix]
        private static void Postfix(EFT.AssetsManager.AssetPoolObject __instance)
        {
            if (__instance == null) return;

            int count = Plugin.PromoteHierarchyTextures(__instance.gameObject, "PooledAsset");
            if ((Plugin.EnableLogging.Value || Plugin.EnableDebugLogging.Value) && count > 0)
            {
                Plugin.LogSource.LogInfo($"[PooledAsset] Promoted {count} textures for {__instance.name} to High res");
            }
        }
    }
}