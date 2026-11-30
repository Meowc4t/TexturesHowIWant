using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace BundlePatcher;

public static partial class BundlePatcherService
{
    public static void AuditBundles(IReadOnlyList<string> targets, byte[] tpkBytes)
    {
        int totalBundles = targets.Count;
        int bundlesWithTextures = 0;
        int totalTextures = 0;
        int promotedTextures = 0;
        var unpromoted = new List<string>();
        var externalDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var am = new AssetsManager();
        am.LoadClassPackage(new MemoryStream(tpkBytes, writable: false));

        foreach (string bundlePath in targets)
        {
            try
            {
                BundleFileInstance bunInst = am.LoadBundleFile(bundlePath, unpackIfPacked: true);
                bool hasTex = false;

                for (int i = 0; i < bunInst.file.BlockAndDirInfo.DirectoryInfos.Count; i++)
                {
                    var dirInfo = bunInst.file.BlockAndDirInfo.DirectoryInfos[i];
                    if ((dirInfo.Flags & 0x04) == 0) continue;

                    AssetsFileInstance afileInst = am.LoadAssetsFileFromBundle(bunInst, i, loadDeps: false);
                    if (!afileInst.file.Metadata.TypeTreeEnabled)
                    {
                        am.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);
                    }

                    // Record external bundle/archive references
                    foreach (var ext in afileInst.file.Metadata.Externals)
                    {
                        if (!string.IsNullOrWhiteSpace(ext.PathName))
                        {
                            externalDeps.Add(ext.PathName.Replace('\\', '/'));
                        }
                    }

                    foreach (AssetFileInfo texInfo in afileInst.file.GetAssetsOfType(AssetClassID.Texture2D))
                    {
                        AssetTypeValueField baseField = am.GetBaseField(afileInst, texInfo);
                        if (baseField == null) continue;

                        hasTex = true;
                        totalTextures++;
                        string texName = baseField["m_Name"].AsString;
                        AssetTypeValueField ignoreField = baseField["m_IgnoreMipmapLimit"];
                        int mipCount = baseField["m_MipCount"].IsDummy ? 1 : baseField["m_MipCount"].AsInt;

                        if ((!ignoreField.IsDummy && ignoreField.AsBool) || (ignoreField.IsDummy && mipCount <= 1))
                        {
                            promotedTextures++;
                        }
                        else
                        {
                            unpromoted.Add($"{Path.GetFileName(bundlePath)} -> {texName} (IsDummy={ignoreField.IsDummy}, Mips={mipCount})");
                        }
                    }
                }

                if (hasTex) bundlesWithTextures++;
                am.UnloadAllBundleFiles();
            }
            catch (Exception ex)
            {
                am.UnloadAllBundleFiles();
                unpromoted.Add($"[ERROR] {Path.GetFileName(bundlePath)}: {ex.Message}");
            }
        }

        // Filter external dependencies to those outside our 5 target subtrees
        string[] coveredPrefixes =
        {
            "assets/content/weapons/",
            "assets/content/items/mods/",
            "assets/content/items/equipment/",
            "assets/content/characters/",
            "assets/content/hands/"
        };

        var outsideDeps = externalDeps
            .Where(p => !p.StartsWith("library/", StringComparison.OrdinalIgnoreCase) &&
                        !p.StartsWith("resources/", StringComparison.OrdinalIgnoreCase) &&
                        !coveredPrefixes.Any(prefix => p.Contains(prefix, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p)
            .ToList();

        string reportPath = Path.Combine(AppContext.BaseDirectory, "audit-report.txt");
        using var sw = new StreamWriter(reportPath);
        sw.WriteLine($"Bundles scanned:          {totalBundles}");
        sw.WriteLine($"Bundles with Texture2D:   {bundlesWithTextures}");
        sw.WriteLine($"Total Texture2D assets:   {totalTextures}");
        sw.WriteLine($"m_IgnoreMipmapLimit=true: {promotedTextures}");
        sw.WriteLine($"Unpromoted / Errors:      {unpromoted.Count}");
        sw.WriteLine($"External refs outside 5:  {outsideDeps.Count}");
        sw.WriteLine(new string('-', 60));
        sw.WriteLine("UNPROMOTED / ERRORS:");
        foreach (string line in unpromoted) sw.WriteLine($"  {line}");
        sw.WriteLine(new string('-', 60));
        sw.WriteLine("EXTERNAL DEPENDENCIES OUTSIDE THE 5 TARGET FOLDERS:");
        foreach (string dep in outsideDeps) sw.WriteLine($"  {dep}");

        MessageBox.Show(
            $"Audit Complete!\n\nPromoted: {promotedTextures} / {totalTextures}\nUnpromoted/Errors: {unpromoted.Count}\nExternal refs outside 5 folders: {outsideDeps.Count}\n\nFull report saved to:\n{reportPath}",
            "Bundle Audit Report",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information
        );
    }
}
