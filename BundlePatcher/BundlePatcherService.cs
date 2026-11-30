using System.Reflection;
using System.Text.Json;

namespace BundlePatcher;

public sealed record PatchSelection(
    string SptRoot,
    bool Weapons,
    bool Mods,
    bool Equipment,
    bool Characters,
    bool Hands,
    bool UserMods,
    string CustomTargetPath
);

public sealed record PatchSummary(int BackedUp, int ReusedExisting, int PatchedBundles, int UpdatedTextures, int Skipped);

public sealed class BackupEntry
{
    public string BackupRelativePath { get; set; } = string.Empty;
    public string OriginalFullPath { get; set; } = string.Empty;
    public List<string> Categories { get; set; } = new();
    public List<long> PatchedTexturePathIds { get; set; } = new();
}

public sealed class BackupManifest
{
    public DateTime CreatedUtc { get; set; }
    public string SptRoot { get; set; } = string.Empty;
    public bool IsLightweight { get; set; }
    public List<BackupEntry> Entries { get; set; } = new();
}

public static partial class BundlePatcherService
{
    public const string ManifestFileName = "backup-manifest.json";
    public const string CurrentBackupFolderName = "Current";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static byte[] LoadEmbeddedTpkBytes()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("classdata.tpk", StringComparison.OrdinalIgnoreCase));

        if (resName != null)
        {
            using Stream? s = asm.GetManifestResourceStream(resName);
            if (s != null)
            {
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        string diskPath = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(diskPath)) return File.ReadAllBytes(diskPath);

        throw new FileNotFoundException("classdata.tpk was neither embedded in the executable nor found next to BundlePatcher.exe.");
    }

    public static bool IsUnityBundleFile(string filePath)
    {
        if (filePath.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            filePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filePath.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 7) return false;
            Span<byte> header = stackalloc byte[7];
            return fs.Read(header) == 7 &&
                   header[0] == (byte)'U' && header[1] == (byte)'n' && header[2] == (byte)'i' &&
                   header[3] == (byte)'t' && header[4] == (byte)'y' && header[5] == (byte)'F' && header[6] == (byte)'S';
        }
        catch
        {
            return false;
        }
    }

    public static void ValidateSptRoot(string sptRoot)
    {
        if (string.IsNullOrWhiteSpace(sptRoot) || !Directory.Exists(sptRoot))
        {
            throw new DirectoryNotFoundException("Please select a valid SPT installation folder first.");
        }

        string exePath = Path.Combine(sptRoot, "EscapeFromTarkov.exe");
        string contentPath = Path.Combine(sptRoot, "EscapeFromTarkov_Data", "StreamingAssets", "Windows", "assets", "content");

        if (!File.Exists(exePath) || !Directory.Exists(contentPath))
        {
            throw new InvalidOperationException(
                "The selected folder does not appear to be an SPT root folder.\n\n" +
                "Please select the main folder containing EscapeFromTarkov.exe and EscapeFromTarkov_Data."
            );
        }

        bool hasSptBinary =
            File.Exists(Path.Combine(sptRoot, "SPT.Server.exe")) ||
            File.Exists(Path.Combine(sptRoot, "SPT.Launcher.exe")) ||
            File.Exists(Path.Combine(sptRoot, "SPT", "SPT.Server.exe")) ||
            Directory.Exists(Path.Combine(sptRoot, "BepInEx"));

        if (!hasSptBinary)
        {
            throw new InvalidOperationException(
                "SPT files (SPT.Server.exe / SPT.Launcher.exe / BepInEx) were not found in this folder.\n\n" +
                "This patcher is strictly for offline SPT installations — never use it on live Escape from Tarkov."
            );
        }
    }

    public static Dictionary<string, HashSet<string>> CollectCategorizedTargets(PatchSelection sel, out string baseRootForBackup)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        void AddFile(string fullPath, string category)
        {
            if (!map.TryGetValue(fullPath, out var cats))
            {
                cats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                map[fullPath] = cats;
            }
            cats.Add(category);
        }

        string custom = sel.CustomTargetPath.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(custom))
        {
            if (File.Exists(custom) && IsUnityBundleFile(custom))
            {
                baseRootForBackup = Path.GetDirectoryName(Path.GetFullPath(custom)) ?? AppContext.BaseDirectory;
                AddFile(Path.GetFullPath(custom), "Override");
                return map;
            }

            if (Directory.Exists(custom))
            {
                baseRootForBackup = Path.GetFullPath(custom);
                foreach (string f in Directory.EnumerateFiles(custom, "*", SearchOption.AllDirectories))
                {
                    if (IsUnityBundleFile(f)) AddFile(Path.GetFullPath(f), "Override");
                }
                return map;
            }

            throw new DirectoryNotFoundException($"Custom path not found: {custom}");
        }

        string sptRoot = sel.SptRoot.Trim().Trim('"');
        ValidateSptRoot(sptRoot);

        baseRootForBackup = Path.GetFullPath(sptRoot);
        string contentRoot = Path.Combine(sptRoot, "EscapeFromTarkov_Data", "StreamingAssets", "Windows", "assets", "content");

        void AddTree(string dir, string category)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (IsUnityBundleFile(f)) AddFile(Path.GetFullPath(f), category);
            }
        }

        if (sel.Weapons)
        {
            AddTree(Path.Combine(contentRoot, "weapons"), "Weapons & Ammo");
            AddTree(Path.Combine(contentRoot, "items", "ammo"), "Weapons & Ammo");
        }
        if (sel.Mods) AddTree(Path.Combine(contentRoot, "items", "mods"), "Mods & Scopes");
        if (sel.Equipment) AddTree(Path.Combine(contentRoot, "items", "equipment"), "Gear & Armor");
        if (sel.Characters) AddTree(Path.Combine(contentRoot, "characters"), "Clothing & Heads");
        if (sel.Hands) AddTree(Path.Combine(contentRoot, "hands"), "Hands & Gloves");
        if (sel.UserMods)
        {
            AddTree(Path.Combine(sptRoot, "SPT_Runtime", "user", "mods"), "Custom Mods");
            AddTree(Path.Combine(sptRoot, "BepInEx", "plugins"), "Custom Mods");
        }

        return map;
    }

    public static List<string> CollectTargetBundles(PatchSelection sel, out string baseRootForBackup) =>
        CollectCategorizedTargets(sel, out baseRootForBackup).Keys.ToList();
}
