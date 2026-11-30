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
                            if (!ignoreField.IsDummy)
                            {
                                if (!ignoreField.AsBool)
                                {
                                    ignoreField.AsBool = true;
                                    texInfo.SetNewData(baseField);
                                    fileModified = true;
                                    localTexCount++;
                                }
                            }
                            else if (TrySliceLegacyTextureToMip0(texInfo, baseField))
                            {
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
                    log($"[Skip] {Path.GetFileName(bundlePath)}: {ex}");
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

    private static bool TrySliceLegacyTextureToMip0(AssetFileInfo texInfo, AssetTypeValueField baseField)
    {
        var mipCountField = baseField["m_MipCount"];
        if (mipCountField.IsDummy || mipCountField.AsInt <= 1)
            return false;

        var imageCountField = baseField["m_ImageCount"];
        if (!imageCountField.IsDummy && imageCountField.AsInt > 1)
            return false;

        int width = baseField["m_Width"].AsInt;
        int height = baseField["m_Height"].AsInt;
        int format = baseField["m_TextureFormat"].AsInt;

        int mip0Bytes = GetMip0ByteSize(width, height, format);
        if (mip0Bytes <= 0)
            return false;

        var streamData = baseField["m_StreamData"];
        uint streamSize = !streamData.IsDummy ? streamData["size"].AsUInt : 0u;

        if (streamSize > 0)
        {
            if (mip0Bytes >= streamSize)
                return false;

            streamData["size"].AsUInt = (uint)mip0Bytes;
        }
        else
        {
            var imgField = baseField["image data"];
            if (imgField.IsDummy || imgField.Value == null)
                return false;

            byte[] oldBytes = imgField.AsByteArray ?? Array.Empty<byte>();
            if (mip0Bytes >= oldBytes.Length)
                return false;

            byte[] mip0Slice = new byte[mip0Bytes];
            Buffer.BlockCopy(oldBytes, 0, mip0Slice, 0, mip0Bytes);
            imgField.AsByteArray = mip0Slice;
        }

        mipCountField.AsInt = 1;

        var completeSizeField = baseField["m_CompleteImageSize"];
        if (!completeSizeField.IsDummy)
            completeSizeField.AsInt = mip0Bytes;

        texInfo.SetNewData(baseField);
        return true;
    }

    private static int GetMip0ByteSize(int width, int height, int textureFormat)
    {
        if (width <= 0 || height <= 0)
            return 0;

        long blocksW = (width + 3L) / 4L;
        long blocksH = (height + 3L) / 4L;
        long blocks = blocksW * blocksH;
        long pixels = (long)width * height;

        long bytes = textureFormat switch
        {
            // 4x4 block-compressed (8 bytes per block)
            10 or 26 or 34 or 45 or 46 => blocks * 8L,
            // 4x4 block-compressed (16 bytes per block)
            12 or 24 or 25 or 27 or 47 => blocks * 16L,
            // Uncompressed 1 byte/pixel
            1 or 63 => pixels,
            // Uncompressed 2 bytes/pixel
            2 or 7 or 9 or 13 or 62 => pixels * 2L,
            // Uncompressed 3 bytes/pixel
            3 => pixels * 3L,
            // Uncompressed 4 bytes/pixel
            4 or 5 or 14 or 18 or 64 => pixels * 4L,
            // Uncompressed 8 bytes/pixel
            17 or 19 or 66 => pixels * 8L,
            // Uncompressed 16 bytes/pixel
            20 => pixels * 16L,
            _ => 0L
        };

        return bytes is > 0 and <= int.MaxValue ? (int)bytes : 0;
    }
}
