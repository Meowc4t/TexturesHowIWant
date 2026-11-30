using System.Collections.Concurrent;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace BundlePatcher;

public static partial class BundlePatcherService
{
    public static PatchSummary ExecutePatch(
        IReadOnlyDictionary<string, HashSet<string>> categorizedTargets,
        string baseRootForBackup,
        bool createBackup,
        bool isLightweight,
        string backupRoot,
        byte[] tpkBytes,
        Action<string> log,
        Action<int, int> onProgress)
    {
        var targets = categorizedTargets.Keys.ToList();
        var newlyPatchedPathIds = new ConcurrentDictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);

        int backedUp = 0;
        int reusedExisting = 0;
        BackupManifest? manifest = null;
        Dictionary<string, BackupEntry>? entryByOriginal = null;

        if (createBackup)
        {
            Directory.CreateDirectory(backupRoot);
            manifest = TryLoadBackupManifest(backupRoot) ?? new BackupManifest
            {
                CreatedUtc = DateTime.UtcNow,
                SptRoot = baseRootForBackup,
                IsLightweight = isLightweight
            };

            if (manifest.IsLightweight != isLightweight)
            {
                string currentMode = manifest.IsLightweight ? "Lightweight Manifest" : "Full File Copy";
                string requestedMode = isLightweight ? "Lightweight Manifest" : "Full File Copy";
                throw new InvalidOperationException(
                    $"An active backup manifest already exists in {currentMode} mode.\n\n" +
                    $"Please run 'Restore Backup...' first before switching to {requestedMode} mode."
                );
            }

            entryByOriginal = manifest.Entries.ToDictionary(e => e.OriginalFullPath, StringComparer.OrdinalIgnoreCase);
            log($"Incremental {(isLightweight ? "lightweight manifest" : "backup")} target: {backupRoot} (existing entries: {entryByOriginal.Count})");

            foreach (var (src, cats) in categorizedTargets)
            {
                if (entryByOriginal.TryGetValue(src, out var existingEntry))
                {
                    bool validExisting = isLightweight || File.Exists(Path.Combine(backupRoot, existingEntry.BackupRelativePath));
                    if (validExisting)
                    {
                        foreach (string c in cats)
                        {
                            if (!existingEntry.Categories.Contains(c, StringComparer.OrdinalIgnoreCase))
                                existingEntry.Categories.Add(c);
                        }
                        reusedExisting++;
                        continue;
                    }
                }

                string rel = string.Empty;
                if (!isLightweight)
                {
                    rel = src.StartsWith(baseRootForBackup, StringComparison.OrdinalIgnoreCase)
                        ? Path.GetRelativePath(baseRootForBackup, src)
                        : Path.GetFileName(src);
                    string dst = Path.Combine(backupRoot, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, overwrite: true);
                }

                var newEntry = new BackupEntry
                {
                    BackupRelativePath = rel,
                    OriginalFullPath = src,
                    Categories = cats.ToList()
                };
                manifest.Entries.Add(newEntry);
                entryByOriginal[src] = newEntry;
                backedUp++;
            }

            SaveBackupManifest(backupRoot, manifest);
            log(isLightweight
                ? $"Lightweight manifest initialized ({backedUp} new target(s), {reusedExisting} existing). Patching bundles..."
                : $"Backup updated: {backedUp} new file(s) copied, {reusedExisting} existing backup(s) preserved. Patching bundles...");
        }

        int patchedBundles = 0;
        int updatedTextures = 0;
        int skipped = 0;
        int processed = 0;

        int maxThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        var parallelOpts = new ParallelOptions { MaxDegreeOfParallelism = maxThreads };

        Parallel.ForEach(
            targets,
            parallelOpts,
            () =>
            {
                var localAm = new AssetsManager();
                localAm.LoadClassPackage(new MemoryStream(tpkBytes, writable: false));
                return localAm;
            },
            (bundlePath, _, localAm) =>
            {
                try
                {
                    BundleFileInstance bunInst = localAm.LoadBundleFile(bundlePath, unpackIfPacked: true);
                    bool bundleModified = false;
                    var localChangedIds = new List<long>();

                    for (int i = 0; i < bunInst.file.BlockAndDirInfo.DirectoryInfos.Count; i++)
                    {
                        var dirInfo = bunInst.file.BlockAndDirInfo.DirectoryInfos[i];
                        if ((dirInfo.Flags & 0x04) == 0) continue;

                        AssetsFileInstance afileInst = localAm.LoadAssetsFileFromBundle(bunInst, i, loadDeps: false);
                        if (!afileInst.file.Metadata.TypeTreeEnabled)
                        {
                            localAm.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);
                        }

                        bool fileModified = false;
                        foreach (AssetFileInfo texInfo in afileInst.file.GetAssetsOfType(AssetClassID.Texture2D))
                        {
                            AssetTypeValueField baseField = localAm.GetBaseField(afileInst, texInfo);
                            if (baseField == null) continue;

                            AssetTypeValueField ignoreField = baseField["m_IgnoreMipmapLimit"];
                            if (!ignoreField.IsDummy && !ignoreField.AsBool)
                            {
                                ignoreField.AsBool = true;
                                texInfo.SetNewData(baseField);
                                fileModified = true;
                                localChangedIds.Add(texInfo.PathId);
                            }
                        }

                        if (fileModified)
                        {
                            dirInfo.SetNewData(afileInst.file);
                            bundleModified = true;
                        }
                    }

                    if (bundleModified)
                    {
                        string uncompressedPath = bundlePath + ".uncompressed.tmp";
                        string compressedPath = bundlePath + ".compressed.tmp";

                        using (var writer = new AssetsFileWriter(uncompressedPath))
                        {
                            bunInst.file.Write(writer);
                        }

                        localAm.UnloadAllBundleFiles();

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

                        newlyPatchedPathIds[bundlePath] = localChangedIds;
                        Interlocked.Increment(ref patchedBundles);
                        Interlocked.Add(ref updatedTextures, localChangedIds.Count);
                    }
                    else
                    {
                        localAm.UnloadAllBundleFiles();
                    }
                }
                catch (Exception ex)
                {
                    localAm.UnloadAllBundleFiles();
                    Interlocked.Increment(ref skipped);
                    log($"[Skip] {Path.GetFileName(bundlePath)}: {ex.Message}");
                }

                int done = Interlocked.Increment(ref processed);
                if (done % 10 == 0 || done == targets.Count)
                {
                    onProgress(done, targets.Count);
                }

                return localAm;
            },
            localAm => localAm.UnloadAll(true)
        );

        if (createBackup && manifest != null && entryByOriginal != null && newlyPatchedPathIds.Count > 0)
        {
            foreach (var (path, ids) in newlyPatchedPathIds)
            {
                if (entryByOriginal.TryGetValue(path, out var entry))
                {
                    entry.PatchedTexturePathIds = entry.PatchedTexturePathIds.Union(ids).ToList();
                }
            }
            SaveBackupManifest(backupRoot, manifest);
        }

        return new PatchSummary(backedUp, reusedExisting, patchedBundles, updatedTextures, skipped);
    }
}
