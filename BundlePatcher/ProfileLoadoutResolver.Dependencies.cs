using System.Text.Json;

namespace BundlePatcher;

public static partial class ProfileLoadoutResolver
{
    public static LoadoutResolutionResult ResolveEquippedBundles(string sptRoot, SptProfileInfo profile, LoadoutSlotSelection slots)
    {
        BundlePatcherService.ValidateSptRoot(sptRoot);

        string streamingWindows = Path.Combine(sptRoot, "EscapeFromTarkov_Data", "StreamingAssets", "Windows");
        string templatesDir = Path.Combine(sptRoot, "SPT_Runtime", "SPT_Data", "database", "templates");
        string itemsJsonPath = Path.Combine(templatesDir, "items.json");
        string custJsonPath = Path.Combine(templatesDir, "customization.json");

        if (!File.Exists(itemsJsonPath) || !File.Exists(custJsonPath))
        {
            throw new FileNotFoundException(
                "Could not find SPT 4.1.* template databases (items.json / customization.json) under SPT_Runtime\\SPT_Data\\database\\templates."
            );
        }

        var (itemTplIds, custIds) = ExtractEquippedIds(profile.ProfilePath, slots);
        var relativeBundlePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void ExtractPrefabPaths(JsonElement entry, HashSet<string> output)
        {
            if (!entry.TryGetProperty("_props", out var props) || props.ValueKind != JsonValueKind.Object) return;

            foreach (string key in new[] { "Prefab", "UsePrefab", "WatchPrefab" })
            {
                if (props.TryGetProperty(key, out var prefabObj) &&
                    prefabObj.ValueKind == JsonValueKind.Object &&
                    prefabObj.TryGetProperty("path", out var pathEl))
                {
                    string rel = (pathEl.GetString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(rel)) output.Add(rel);
                }
            }
        }

        using (var itemsDoc = JsonDocument.Parse(File.ReadAllText(itemsJsonPath)))
        {
            foreach (string tpl in itemTplIds)
            {
                if (itemsDoc.RootElement.TryGetProperty(tpl, out var entry))
                {
                    ExtractPrefabPaths(entry, relativeBundlePaths);
                }
            }
        }

        using (var custDoc = JsonDocument.Parse(File.ReadAllText(custJsonPath)))
        {
            foreach (string cid in custIds)
            {
                if (custDoc.RootElement.TryGetProperty(cid, out var entry))
                {
                    ExtractPrefabPaths(entry, relativeBundlePaths);
                }
            }
        }

        var depGraph = LoadWindowsDependencyGraph(Path.Combine(streamingWindows, "Windows.json"));
        var resolvedFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pendingQueue = new Queue<string>();

        foreach (string rel in relativeBundlePaths)
        {
            string normalizedRel = rel.Replace('\\', '/');
            string full = Path.GetFullPath(Path.Combine(streamingWindows, normalizedRel.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(full) && BundlePatcherService.IsUnityBundleFile(full) && resolvedFullPaths.Add(full))
            {
                pendingQueue.Enqueue(normalizedRel);
            }
        }

        while (pendingQueue.Count > 0)
        {
            string currentRel = pendingQueue.Dequeue();
            if (!depGraph.TryGetValue(currentRel, out var deps)) continue;

            foreach (string depRel in deps)
            {
                // Skip global engine bundles (shaders, cubemaps, defaultmaterial); follow item/character asset dependencies
                if (!depRel.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) continue;

                string depFull = Path.GetFullPath(Path.Combine(streamingWindows, depRel.Replace('/', Path.DirectorySeparatorChar)));
                if (File.Exists(depFull) && BundlePatcherService.IsUnityBundleFile(depFull) && resolvedFullPaths.Add(depFull))
                {
                    pendingQueue.Enqueue(depRel);
                }
            }
        }

        return new LoadoutResolutionResult(
            profile,
            itemTplIds.Count + custIds.Count,
            resolvedFullPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList()
        );
    }

    private static Dictionary<string, List<string>> LoadWindowsDependencyGraph(string windowsJsonPath)
    {
        var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(windowsJsonPath)) return graph;

        using var doc = JsonDocument.Parse(File.ReadAllText(windowsJsonPath));
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return graph;

        foreach (var bundleProp in doc.RootElement.EnumerateObject())
        {
            if (bundleProp.Value.ValueKind != JsonValueKind.Object) continue;
            if (!bundleProp.Value.TryGetProperty("Dependencies", out var depsEl) || depsEl.ValueKind != JsonValueKind.Array) continue;

            var list = new List<string>();
            foreach (var dep in depsEl.EnumerateArray())
            {
                string? s = dep.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
            }

            if (list.Count > 0)
            {
                graph[bundleProp.Name] = list;
            }
        }

        return graph;
    }
}
