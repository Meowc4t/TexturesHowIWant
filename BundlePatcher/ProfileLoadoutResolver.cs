using System.Text.Json;

namespace BundlePatcher;

public sealed record SptProfileInfo(string ProfilePath, string Nickname, string Side, int Level)
{
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Nickname)
            ? Path.GetFileNameWithoutExtension(ProfilePath)
            : $"{Nickname} ({Side} Lvl {Level}) — {Path.GetFileName(ProfilePath)}";
}

public sealed record LoadoutSlotSelection(
    bool PrimaryWeapon,
    bool SecondaryWeapon,
    bool Holster,
    bool Melee,
    bool HeadwearAndFace,
    bool RigAndArmor,
    bool Backpack,
    bool ClothingAndHead,
    bool HandsAndGloves
);

public sealed record LoadoutResolutionResult(
    SptProfileInfo Profile,
    int EquippedItemsCount,
    List<string> BundlePaths
);

public static partial class ProfileLoadoutResolver
{
    public static List<SptProfileInfo> DiscoverProfiles(string sptRoot)
    {
        var list = new List<SptProfileInfo>();
        string profilesDir = Path.Combine(sptRoot, "SPT_Runtime", "user", "profiles");
        if (!Directory.Exists(profilesDir)) return list;

        foreach (string file in Directory.EnumerateFiles(profilesDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (!doc.RootElement.TryGetProperty("characters", out var chars)) continue;
                if (!chars.TryGetProperty("pmc", out var pmc)) continue;

                string nickname = "";
                string side = "PMC";
                int level = 1;

                if (pmc.TryGetProperty("Info", out var info))
                {
                    if (info.TryGetProperty("Nickname", out var n)) nickname = n.GetString() ?? "";
                    if (info.TryGetProperty("Side", out var s)) side = s.GetString() ?? "PMC";
                    if (info.TryGetProperty("Level", out var l) && l.TryGetInt32(out int lvl)) level = lvl;
                }

                list.Add(new SptProfileInfo(file, nickname, side, level));
            }
            catch
            {
                // Skip non-profile JSON files
            }
        }

        return list;
    }

    private static HashSet<string> BuildAllowedSlots(LoadoutSlotSelection slots)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (slots.PrimaryWeapon) allowed.Add("FirstPrimaryWeapon");
        if (slots.SecondaryWeapon) allowed.Add("SecondPrimaryWeapon");
        if (slots.Holster) allowed.Add("Holster");
        if (slots.Melee) allowed.Add("Scabbard");
        if (slots.HeadwearAndFace)
        {
            allowed.Add("Headwear");
            allowed.Add("Earpiece");
            allowed.Add("Eyewear");
            allowed.Add("FaceCover");
        }
        if (slots.RigAndArmor)
        {
            allowed.Add("TacticalVest");
            allowed.Add("ArmorVest");
            allowed.Add("ArmBand");
        }
        if (slots.Backpack) allowed.Add("Backpack");
        return allowed;
    }

    private static (HashSet<string> ItemTpls, HashSet<string> CustIds) ExtractEquippedIds(string profilePath, LoadoutSlotSelection slots)
    {
        var itemTplIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var custIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowedSlots = BuildAllowedSlots(slots);

        using var profileDoc = JsonDocument.Parse(File.ReadAllText(profilePath));
        var pmc = profileDoc.RootElement.GetProperty("characters").GetProperty("pmc");

        if (allowedSlots.Count > 0 &&
            pmc.TryGetProperty("Inventory", out var inv) &&
            inv.TryGetProperty("equipment", out var eqProp) &&
            inv.TryGetProperty("items", out var itemsProp) &&
            itemsProp.ValueKind == JsonValueKind.Array)
        {
            string equipmentRootId = eqProp.GetString() ?? "";
            var childrenByParent = new Dictionary<string, List<JsonElement>>(StringComparer.OrdinalIgnoreCase);
            var directEquippedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in itemsProp.EnumerateArray())
            {
                string id = item.TryGetProperty("_id", out var idEl) ? (idEl.GetString() ?? "") : "";
                string parentId = item.TryGetProperty("parentId", out var pEl) ? (pEl.GetString() ?? "") : "";
                string slotId = item.TryGetProperty("slotId", out var sEl) ? (sEl.GetString() ?? "") : "";

                if (string.IsNullOrEmpty(parentId)) continue;

                if (!childrenByParent.TryGetValue(parentId, out var kids))
                {
                    kids = new List<JsonElement>();
                    childrenByParent[parentId] = kids;
                }
                kids.Add(item);

                if (string.Equals(parentId, equipmentRootId, StringComparison.OrdinalIgnoreCase) &&
                    allowedSlots.Contains(slotId) &&
                    !string.IsNullOrEmpty(id))
                {
                    directEquippedIds.Add(id);
                    if (item.TryGetProperty("_tpl", out var tplEl))
                    {
                        string tpl = tplEl.GetString() ?? "";
                        if (!string.IsNullOrEmpty(tpl)) itemTplIds.Add(tpl);
                    }
                }
            }

            var queue = new Queue<string>(directEquippedIds);
            while (queue.Count > 0)
            {
                string currentParent = queue.Dequeue();
                if (!childrenByParent.TryGetValue(currentParent, out var kids)) continue;

                foreach (var child in kids)
                {
                    if (child.TryGetProperty("_tpl", out var tplEl))
                    {
                        string tpl = tplEl.GetString() ?? "";
                        if (!string.IsNullOrEmpty(tpl)) itemTplIds.Add(tpl);
                    }
                    if (child.TryGetProperty("_id", out var childIdEl))
                    {
                        string childId = childIdEl.GetString() ?? "";
                        if (!string.IsNullOrEmpty(childId)) queue.Enqueue(childId);
                    }
                }
            }
        }

        if (pmc.TryGetProperty("Customization", out var custObj) && custObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in custObj.EnumerateObject())
            {
                bool include = prop.Name switch
                {
                    "Head" or "Body" or "Feet" => slots.ClothingAndHead,
                    "Hands" => slots.HandsAndGloves,
                    _ => false
                };

                if (include)
                {
                    string val = prop.Value.GetString() ?? "";
                    if (!string.IsNullOrEmpty(val)) custIds.Add(val);
                }
            }
        }

        return (itemTplIds, custIds);
    }
}
