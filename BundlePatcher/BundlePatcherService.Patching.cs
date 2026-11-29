using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace BundlePatcher;

public static partial class BundlePatcherService
{
    public static PatchSummary ExecutePatch(
        IReadOnlyList<string> targets,
        string baseRootForBackup,
        bool createBackup,
        string backupRoot,
        byte[] tpkBytes,
        Action<string> log,
        Action<int, int> onProgress)
    {
        int backedUp = 0;
        if (createBackup)
        {
            log($"Creating backup in: {backupRoot}");
            Directory.CreateDirectory(backupRoot);
            var manifestEntries = new List<BackupEntry>(targets.Count);

            foreach (string src in targets)
            {
                string rel = src.StartsWith(baseRootForBackup, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetRelativePath(baseRootForBackup, src)
                    : Path.GetFileName(src);
                string dst = Path.Combine(backupRoot, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(src, dst, overwrite: true);
                manifestEntries.Add(new BackupEntry(rel, src));
                backedUp++;
            }

            SaveBackupManifest(backupRoot, manifestEntries);
            log($"Backup & manifest saved ({backedUp} file(s)). Patching bundles...");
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
                    int localTexCount = 0;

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
                                localTexCount++;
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

                        Interlocked.Increment(ref patchedBundles);
                        Interlocked.Add(ref updatedTextures, localTexCount);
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

        return new PatchSummary(backedUp, patchedBundles, updatedTextures, skipped);
    }
}
