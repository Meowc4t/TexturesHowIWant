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
                        AssetTypeTemplateField? legacyTexTemplate = null;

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
                            else if (TryUpgradeLegacyTexture2DTo2022(localAm, texInfo, baseField))
                            {
                                fileModified = true;
                                legacyTexTemplate ??= baseField.TemplateField;
                                localTexCount++;
                            }
                        }

                        if (legacyTexTemplate != null)
                        {
                            afileInst.file.Metadata.UnityVersion = "2022.3.43f1";
                            if (afileInst.file.Metadata.TypeTreeEnabled)
                            {
                                var ttType = afileInst.file.Metadata.FindTypeTreeTypeByID((int)AssetClassID.Texture2D);
                                if (ttType != null)
                                {
                                    InsertMipmapLimitNodesIntoTypeTree(ttType, legacyTexTemplate);
                                }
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

    private static bool TryUpgradeLegacyTexture2DTo2022(
        AssetsManager am,
        AssetFileInfo texInfo,
        AssetTypeValueField oldBaseField)
    {
        var cldb = am.LoadClassDatabaseFromPackage("2022.3.43f1");
        if (cldb == null) return false;

        var cldbType = cldb.FindAssetClassByID((int)AssetClassID.Texture2D);
        if (cldbType == null) return false;

        var newTemplate = new AssetTypeTemplateField();
        newTemplate.FromClassDatabase(cldb, cldbType, false);

        AssetTypeValueField newBaseField = ValueBuilder.DefaultValueFieldFromTemplate(newTemplate);
        CopyMatchingFields(oldBaseField, newBaseField);

        var newIgnore = newBaseField["m_IgnoreMipmapLimit"];
        if (newIgnore.IsDummy) return false;
        newIgnore.AsBool = true;

        var newGroup = newBaseField["m_MipmapLimitGroupName"];
        if (!newGroup.IsDummy) newGroup.AsString = string.Empty;

        texInfo.SetNewData(newBaseField);
        return true;
    }


    private static void CopyMatchingFields(AssetTypeValueField src, AssetTypeValueField dst)
    {
        if (src == null || dst == null || src.IsDummy || dst.IsDummy) return;

        if (src.TemplateField.IsArray && dst.TemplateField.IsArray)
        {
            var srcChildren = src.TemplateField.Children;
            if (srcChildren != null && srcChildren.Count >= 2 && srcChildren[1].ValueType == AssetValueType.UInt8)
            {
                byte[] bytes = src.Value != null ? (src.AsByteArray ?? Array.Empty<byte>()) : Array.Empty<byte>();
                dst.Value = new AssetTypeValue(AssetValueType.ByteArray, bytes);
                return;
            }

            int count = src.Children?.Count ?? 0;
            var dstChildrenTemplates = dst.TemplateField.Children;
            if (dstChildrenTemplates == null || dstChildrenTemplates.Count < 2) return;

            var itemTemplate = dstChildrenTemplates[1];
            var newChildren = new List<AssetTypeValueField>(count);
            for (int i = 0; i < count; i++)
            {
                var childDst = ValueBuilder.DefaultValueFieldFromTemplate(itemTemplate);
                CopyMatchingFields(src.Children![i], childDst);
                newChildren.Add(childDst);
            }
            dst.Children = newChildren;
            dst.Value = new AssetTypeValue(AssetValueType.Array, new AssetTypeArrayInfo { size = count });
            return;
        }

        if ((src.Children == null || src.Children.Count == 0) &&
            (dst.Children == null || dst.Children.Count == 0))
        {
            if (src.Value != null)
            {
                dst.Value = new AssetTypeValue(src.Value.ValueType, src.Value.AsObject);
            }
            return;
        }

        if (dst.Children == null) return;
        foreach (var dstChild in dst.Children)
        {
            var srcChild = src[dstChild.FieldName];
            if (srcChild != null && !srcChild.IsDummy)
            {
                CopyMatchingFields(srcChild, dstChild);
            }
        }
    }

    private static void InsertMipmapLimitNodesIntoTypeTree(TypeTreeType ttType, AssetTypeTemplateField oldTexTemplate)
    {
        byte[] oldBuf = ttType.StringBufferBytes ?? Array.Empty<byte>();
        byte[] addBytes = System.Text.Encoding.ASCII.GetBytes("m_IgnoreMipmapLimit\0m_MipmapLimitGroupName\0");
        uint ignoreNameOffset = (uint)oldBuf.Length;
        uint groupNameOffset = (uint)(oldBuf.Length + "m_IgnoreMipmapLimit\0".Length);

        byte[] newBuf = new byte[oldBuf.Length + addBytes.Length];
        Buffer.BlockCopy(oldBuf, 0, newBuf, 0, oldBuf.Length);
        Buffer.BlockCopy(addBytes, 0, newBuf, oldBuf.Length, addBytes.Length);
        ttType.StringBufferBytes = newBuf;

        int mipCountIdx = -1;
        int nameIdx = -1;
        uint boolTypeOffset = 0;
        uint stringTypeOffset = 0;
        int level1Idx = -1;

        for (int i = 0; i < ttType.Nodes.Count; i++)
        {
            var n = ttType.Nodes[i];
            if (n.Level != 1) continue;

            level1Idx++;
            if (level1Idx >= oldTexTemplate.Children.Count) break;

            var tf = oldTexTemplate.Children[level1Idx];
            if (tf.Type == "bool" && boolTypeOffset == 0) boolTypeOffset = n.TypeStrOffset;
            if (tf.Type == "string" && stringTypeOffset == 0) stringTypeOffset = n.TypeStrOffset;
            if (tf.Name == "m_MipCount") mipCountIdx = i;
            if (tf.Name == "m_Name") nameIdx = i;
        }

        if (mipCountIdx < 0) return;

        var stringChildTemplates = new List<TypeTreeNode>();
        if (nameIdx >= 0)
        {
            for (int j = nameIdx + 1; j < ttType.Nodes.Count && ttType.Nodes[j].Level > 1; j++)
            {
                stringChildTemplates.Add(ttType.Nodes[j]);
            }
        }

        int insertAt = mipCountIdx + 1;
        var toInsert = new List<TypeTreeNode>
        {
            new TypeTreeNode
            {
                Version = 1,
                Level = 1,
                TypeFlags = 0,
                TypeStrOffset = boolTypeOffset,
                NameStrOffset = ignoreNameOffset,
                ByteSize = 1,
                Index = 0,
                MetaFlags = 0
            },
            new TypeTreeNode
            {
                Version = 1,
                Level = 1,
                TypeFlags = 0,
                TypeStrOffset = stringTypeOffset,
                NameStrOffset = groupNameOffset,
                ByteSize = -1,
                Index = 0,
                MetaFlags = 0x4000
            }
        };

        foreach (var child in stringChildTemplates)
        {
            toInsert.Add(new TypeTreeNode
            {
                Version = child.Version,
                Level = child.Level,
                TypeFlags = child.TypeFlags,
                TypeStrOffset = child.TypeStrOffset,
                NameStrOffset = child.NameStrOffset,
                ByteSize = child.ByteSize,
                Index = child.Index,
                MetaFlags = child.MetaFlags
            });
        }

        ttType.Nodes.InsertRange(insertAt, toInsert);
        for (int k = 0; k < ttType.Nodes.Count; k++)
        {
            ttType.Nodes[k].Index = (uint)k;
        }
    }
}
