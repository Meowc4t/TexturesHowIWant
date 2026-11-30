using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace BundlePatcher;

public static partial class BundlePatcherService
{
    public static string InferCategoryFromPath(string fullPath)
    {
        string norm = fullPath.Replace('/', '\\');
        if (norm.Contains("\\assets\\content\\weapons\\", StringComparison.OrdinalIgnoreCase) ||
            norm.Contains("\\assets\\content\\items\\ammo\\", StringComparison.OrdinalIgnoreCase))
            return "Weapons & Ammo";
        if (norm.Contains("\\assets\\content\\items\\mods\\", StringComparison.OrdinalIgnoreCase))
            return "Mods & Scopes";
        if (norm.Contains("\\assets\\content\\items\\equipment\\", StringComparison.OrdinalIgnoreCase))
            return "Gear & Armor";
        if (norm.Contains("\\assets\\content\\characters\\", StringComparison.OrdinalIgnoreCase))
            return "Clothing & Heads";
        if (norm.Contains("\\assets\\content\\hands\\", StringComparison.OrdinalIgnoreCase))
            return "Hands & Gloves";
        if (norm.Contains("\\SPT_Runtime\\user\\mods\\", StringComparison.OrdinalIgnoreCase) ||
            norm.Contains("\\BepInEx\\plugins\\", StringComparison.OrdinalIgnoreCase))
            return "Custom Mods";
        return "Custom / Legacy";
    }

    public static void SaveBackupManifest(string backupRoot, BackupManifest manifest)
    {
        Directory.CreateDirectory(backupRoot);
        string json = JsonSerializer.Serialize(manifest, JsonOpts);
        File.WriteAllText(Path.Combine(backupRoot, ManifestFileName), json);
    }

    public static BackupManifest? TryLoadBackupManifest(string backupFolder)
    {
        string manifestPath = Path.Combine(backupFolder, ManifestFileName);
        if (!File.Exists(manifestPath)) return null;

        string json = File.ReadAllText(manifestPath);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(json);
        if (manifest == null) return null;

        foreach (var entry in manifest.Entries)
        {
            entry.Categories ??= new List<string>();
            entry.PatchedTexturePathIds ??= new List<long>();
            if (entry.Categories.Count == 0 && !string.IsNullOrWhiteSpace(entry.OriginalFullPath))
            {
                entry.Categories.Add(InferCategoryFromPath(entry.OriginalFullPath));
            }
        }

        return manifest;
    }

    public static int RestoreBackup(
        string backupFolder,
        string fallbackTargetRoot,
        HashSet<string>? selectedCategories,
        Action<int, int> onProgress)
    {
        BackupManifest? manifest = TryLoadBackupManifest(backupFolder);
        if (manifest != null && manifest.Entries.Count > 0)
        {
            var remainingEntries = new List<BackupEntry>();
            var entriesToRestore = new List<BackupEntry>();

            foreach (var entry in manifest.Entries)
            {
                if (selectedCategories != null && selectedCategories.Count > 0)
                {
                    entry.Categories.RemoveAll(c => selectedCategories.Contains(c));
                }
                else
                {
                    entry.Categories.Clear();
                }

                if (entry.Categories.Count == 0)
                    entriesToRestore.Add(entry);
                else
                    remainingEntries.Add(entry);
            }

            int restoredCount = 0;
            byte[]? tpkBytes = manifest.IsLightweight ? LoadEmbeddedTpkBytes() : null;
            AssetsManager? localAm = null;

            if (manifest.IsLightweight && tpkBytes != null)
            {
                localAm = new AssetsManager();
                localAm.LoadClassPackage(new MemoryStream(tpkBytes, writable: false));
            }

            try
            {
                for (int i = 0; i < entriesToRestore.Count; i++)
                {
                    BackupEntry entry = entriesToRestore[i];
                    if (manifest.IsLightweight && localAm != null)
                    {
                        if (File.Exists(entry.OriginalFullPath) && entry.PatchedTexturePathIds.Count > 0 &&
                            UnpatchBundleInPlace(entry.OriginalFullPath, entry.PatchedTexturePathIds, localAm))
                        {
                            restoredCount++;
                        }
                    }
                    else
                    {
                        string src = Path.Combine(backupFolder, entry.BackupRelativePath);
                        if (File.Exists(src))
                        {
                            string? destDir = Path.GetDirectoryName(entry.OriginalFullPath);
                            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                            File.Copy(src, entry.OriginalFullPath, overwrite: true);
                            File.Delete(src);
                            restoredCount++;
                        }
                    }

                    if ((i + 1) % 10 == 0 || i + 1 == entriesToRestore.Count)
                    {
                        onProgress(i + 1, entriesToRestore.Count);
                    }
                }
            }
            finally
            {
                localAm?.UnloadAll(true);
            }

            

            if (remainingEntries.Count > 0)
            {
                manifest.Entries = remainingEntries;
                SaveBackupManifest(backupFolder, manifest);
            }
            else
            {
                string manifestPath = Path.Combine(backupFolder, ManifestFileName);
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }

            return restoredCount;
        }

        string[] allFiles = Directory.GetFiles(backupFolder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        int restored = 0;
        for (int i = 0; i < allFiles.Length; i++)
        {
            string src = allFiles[i];
            string rel = Path.GetRelativePath(backupFolder, src);
            string dst = Path.Combine(fallbackTargetRoot, rel);
            string? destDir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            File.Copy(src, dst, overwrite: true);
            restored++;

            if ((i + 1) % 10 == 0 || i + 1 == allFiles.Length)
            {
                onProgress(i + 1, allFiles.Length);
            }
        }

        return restored;
    }

        private static bool UnpatchBundleInPlace(string bundlePath, List<long> pathIds, AssetsManager am)
    {
        var targetIds = new HashSet<long>(pathIds);
        BundleFileInstance bunInst = am.LoadBundleFile(bundlePath, unpackIfPacked: true);
        bool bundleModified = false;

        for (int i = 0; i < bunInst.file.BlockAndDirInfo.DirectoryInfos.Count; i++)
        {
            var dirInfo = bunInst.file.BlockAndDirInfo.DirectoryInfos[i];
            if ((dirInfo.Flags & 0x04) == 0) continue;

            AssetsFileInstance afileInst = am.LoadAssetsFileFromBundle(bunInst, i, loadDeps: false);
            if (!afileInst.file.Metadata.TypeTreeEnabled)
            {
                am.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);
            }

            bool fileModified = false;
            foreach (AssetFileInfo texInfo in afileInst.file.GetAssetsOfType(AssetClassID.Texture2D))
            {
                if (!targetIds.Contains(texInfo.PathId)) continue;

                AssetTypeValueField baseField = am.GetBaseField(afileInst, texInfo);
                if (baseField == null) continue;

                AssetTypeValueField ignoreField = baseField["m_IgnoreMipmapLimit"];
                if (!ignoreField.IsDummy && ignoreField.AsBool)
                {
                    ignoreField.AsBool = false;
                    texInfo.SetNewData(baseField);
                    fileModified = true;
                }
            }

            if (fileModified)
            {
                dirInfo.SetNewData(afileInst.file);
                bundleModified = true;
            }
        }

        if (!bundleModified)
        {
            am.UnloadAllBundleFiles();
            return false;
        }

        string uncompressedPath = bundlePath + ".uncompressed.tmp";
        string compressedPath = bundlePath + ".compressed.tmp";

        using (var writer = new AssetsFileWriter(uncompressedPath))
        {
            bunInst.file.Write(writer);
        }

        am.UnloadAllBundleFiles();

        var newBundle = new AssetBundleFile();
        using (var fs = File.OpenRead(uncompressedPath))
        {
            newBundle.Read(new AssetsFileReader(fs));
            using (var packWriter = new AssetsFileWriter(compressedPath))
            {
                newBundle.Pack(packWriter, AssetBundleCompressionType.LZ4);
            }
            newBundle.Close();
        }

        File.Delete(uncompressedPath);
        File.Move(compressedPath, bundlePath, overwrite: true);
        return true;
    }
}
