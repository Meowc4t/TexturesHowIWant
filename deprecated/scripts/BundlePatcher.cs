using AssetsTools.NET;
using AssetsTools.NET.Extra;

string tpkPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
if (!File.Exists(tpkPath))
{
    Console.WriteLine("Missing classdata.tpk next to BundlePatcher.exe!");
    Console.WriteLine("Place classdata.tpk (Unity 2022.3.43f1) next to BundlePatcher.exe and try again.");
    Console.ReadKey();
    return;
}

string inputPath = args.Length > 0 ? args[0].Trim('"') : AppContext.BaseDirectory;
bool inspectMode = args.Length > 1 && string.Equals(args[1], "--inspect", StringComparison.OrdinalIgnoreCase);
List<string> bundleFiles = new();

if (File.Exists(inputPath) && inputPath.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
{
    bundleFiles.Add(inputPath);
}
else if (Directory.Exists(inputPath))
{
    string streamingAssetsRoot = Path.Combine(
        inputPath,
        "EscapeFromTarkov_Data",
        "StreamingAssets",
        "Windows",
        "assets",
        "content"
    );

    if (Directory.Exists(streamingAssetsRoot))
    {
        string[] targetSubfolders =
        {
            Path.Combine(streamingAssetsRoot, "weapons"),
            Path.Combine(streamingAssetsRoot, "items", "mods"),
            Path.Combine(streamingAssetsRoot, "items", "equipment"),
            Path.Combine(streamingAssetsRoot, "characters"),
            Path.Combine(streamingAssetsRoot, "hands")
        };

        foreach (string sub in targetSubfolders)
        {
            if (Directory.Exists(sub))
            {
                bundleFiles.AddRange(Directory.EnumerateFiles(sub, "*.bundle", SearchOption.AllDirectories));
            }
        }
    }
    else
    {
        bundleFiles.AddRange(Directory.EnumerateFiles(inputPath, "*.bundle", SearchOption.AllDirectories));
    }
}
else
{
    Console.WriteLine($"Path not found: {inputPath}");
    Console.WriteLine("Usage: BundlePatcher.exe \"<Path_To_Bundle_Or_Folder>\" [--inspect]");
    return;
}

if (bundleFiles.Count == 0)
{
    Console.WriteLine("No .bundle files found.");
    return;
}

var am = new AssetsManager();
am.LoadClassPackage(tpkPath);

if (inspectMode)
{
    BundleFileInstance b = am.LoadBundleFile(bundleFiles[0], unpackIfPacked: true);
    for (int i = 0; i < b.file.BlockAndDirInfo.DirectoryInfos.Count; i++)
    {
        var d = b.file.BlockAndDirInfo.DirectoryInfos[i];
        if ((d.Flags & 0x04) == 0) continue;

        AssetsFileInstance af = am.LoadAssetsFileFromBundle(b, i, loadDeps: false);
        if (!af.file.Metadata.TypeTreeEnabled)
        {
            am.LoadClassDatabaseFromPackage(af.file.Metadata.UnityVersion);
        }

        foreach (AssetFileInfo tex in af.file.GetAssetsOfType(AssetClassID.Texture2D))
        {
            var f = am.GetBaseField(af, tex);
            Console.WriteLine($"Texture: {f["m_Name"].AsString} ({f["m_Width"].AsInt}x{f["m_Height"].AsInt})");
            foreach (var child in f.Children)
            {
                if (child.FieldName.Contains("Mip", StringComparison.OrdinalIgnoreCase) ||
                    child.FieldName.Contains("Limit", StringComparison.OrdinalIgnoreCase) ||
                    child.FieldName.Contains("Read", StringComparison.OrdinalIgnoreCase) ||
                    child.FieldName.Contains("Stream", StringComparison.OrdinalIgnoreCase))
                {
                    string val = child.Value != null ? child.AsString : "<complex>";
                    Console.WriteLine($"  {child.FieldName} ({child.TypeName}) = {val}");
                }
            }
        }
    }
    am.UnloadAllBundleFiles();
    return;
}

Console.WriteLine($"Target: {inputPath}");
Console.WriteLine($"Found {bundleFiles.Count} .bundle file(s) (recursive).");
Console.WriteLine("WARNING: Make sure you have a backup before patching. Offline SPT ONLY!");
Console.Write("Type YES to patch (sets m_IgnoreMipmapLimit = true): ");
if (!string.Equals(Console.ReadLine()?.Trim(), "YES", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("Aborted.");
    return;
}

int bundlesPatched = 0;
int texturesUpdated = 0;

foreach (string bundlePath in bundleFiles)
{
    try
    {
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
                AssetTypeValueField baseField = am.GetBaseField(afileInst, texInfo);
                if (baseField == null) continue;

                AssetTypeValueField ignoreField = baseField["m_IgnoreMipmapLimit"];
                if (!ignoreField.IsDummy && !ignoreField.AsBool)
                {
                    ignoreField.AsBool = true;
                    texInfo.SetNewData(baseField);
                    fileModified = true;
                    texturesUpdated++;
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

            // Step 1: Write executes the replacer on dirInfo
            using (var writer = new AssetsFileWriter(uncompressedPath))
            {
                bunInst.file.Write(writer);
            }

            am.UnloadAllBundleFiles();

            // Step 2: Re-read the written bundle and LZ4-pack it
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
            bundlesPatched++;

            if (bundlesPatched % 50 == 0)
            {
                Console.WriteLine($"Patched {bundlesPatched}/{bundleFiles.Count} bundles ({texturesUpdated} textures)...");
            }
        }
        else
        {
            am.UnloadAllBundleFiles();
        }
    }
    catch (Exception ex)
    {
        am.UnloadAllBundleFiles();
        Console.WriteLine($"[Skip] {Path.GetFileName(bundlePath)}: {ex.Message}");
    }
}

Console.WriteLine($"Done! Patched {texturesUpdated} Texture2D assets across {bundlesPatched} bundle(s).");
