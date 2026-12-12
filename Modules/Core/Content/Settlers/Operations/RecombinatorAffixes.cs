using GameServer.Core;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Modules.Settlers.Operations;

sealed class RecombinatorAffixes
{
    const int Crafted = 9;
    const int Veiled = 26;
    const int Unveiled = 28;

    static readonly Lazy<ILookup<int, int>> ElevatedSources = new(() =>
    {
        var upgrades = new List<(int Source, int Target)>();
        foreach (var row in ClientTables.TableOrEmpty("InfluenceModUpgrades"))
            if (row.Bool("HighestTier") && row.IntOrNull("InfluenceMod") is int source
                && row.IntOrNull("UpgradedMod") is int target && source != target)
                upgrades.Add((source, target));
        return upgrades.ToLookup(x => x.Target, x => x.Source);
    });

    readonly ItemCatalog.BaseType type;
    readonly ModCatalog mods;
    readonly EssenceCrafting essences;
    readonly HashSet<string> baseTags;
    readonly HashSet<string> influenceTags;
    readonly HashSet<ushort> hashes = [];
    readonly HashSet<int> families = [];
    bool hasExclusive;
    int prefixes, suffixes;

    public int SideLimit { get; }

    public RecombinatorAffixes(Item item, ItemCatalog.BaseType type, ModCatalog mods, ItemRolls rolls, EssenceCrafting essences)
    {
        this.type = type;
        this.mods = mods;
        this.essences = essences;
        SideLimit = type.Class.Contains("Jewel", StringComparison.OrdinalIgnoreCase) ? 2 : 3;

        baseTags = new(type.Tags);
        var affixTag = ClusterJewels.ThemeOf(type, item)?.Tag ?? GameLogicOrNull?.ItemAffixTag(item, mods);
        if (!string.IsNullOrEmpty(affixTag)) baseTags.Add(affixTag);
        foreach (var mod in item.Mods)
            if (mod.Section is ModSection.Implicit or ModSection.Enchant && mods.ByHash(mod.Hash) is { } def)
                baseTags.UnionWith(def.AddedTags);

        influenceTags = new(baseTags);
        influenceTags.UnionWith(rolls.TagsWith(type, item.Influences));
    }

    static bool IsExclusive(ModCatalog.Mod def) => def.EssenceOnly || def.Domain is Crafted or Veiled or Unveiled;

    public bool IsOrdinary(ModCatalog.Mod def) =>
        def.Domain == type.ModDomain && !IsExclusive(def) && !ElevatedSources.Value.Contains(def.Row)
        && def.WeightFor(baseTags) > 0;

    public bool CanCarry(ModCatalog.Mod def)
    {
        if (def.GenerationType is not (ItemRolls.Prefix or ItemRolls.Suffix)) return false;
        if (def.EssenceOnly)
            return def.Domain == type.ModDomain
                && essences.All.Any(e => e.ModRows.TryGetValue(type.Class, out int row) && row == def.Row);
        if (def.Domain == Crafted)
            return Bench.All.Any(recipe => recipe.Mod?.Row == def.Row && recipe.Classes.Contains(type.ClassRow));
        if (def.Domain == Veiled) return type.CanHaveVeiledMods;
        if (def.Domain == Unveiled)
            return type.CanHaveVeiledMods && (def.WeightFor(influenceTags) > 0 || CanCarryMemberVeil(def));
        if (def.Domain != type.ModDomain) return false;

        // Elevated rows do not spawn. The corresponding T1's tags determine which influence and base can carry one.
        if (ElevatedSources.Value.Contains(def.Row))
            return ElevatedSources.Value[def.Row].Any(row => mods.Row(row) is { } source
                && source.Domain == type.ModDomain && source.WeightFor(baseTags) == 0
                && source.WeightFor(influenceTags) > 0);

        // Transferring an existing modifier does not roll a new one at the output item level.
        return def.WeightFor(influenceTags) > 0;
    }

    bool CanCarryMemberVeil(ModCatalog.Mod def)
    {
        var memberTags = def.SpawnWeights.Where(w => w.Weight > 0
            && (w.Tag.EndsWith("_veiled_prefix", StringComparison.Ordinal)
                || w.Tag.EndsWith("_veiled_suffix", StringComparison.Ordinal)));
        foreach (var (tag, _) in memberTags)
        {
            var tags = new HashSet<string>(influenceTags) { tag };
            if (def.WeightFor(tags) > 0) return true;
        }
        return false;
    }

    public bool TryAdd(ModCatalog.Mod def)
    {
        if (!CanCarry(def) || hashes.Contains(def.Hash) || def.Families.Any(families.Contains)) return false;
        bool exclusive = IsExclusive(def);
        if (exclusive && hasExclusive) return false;

        if (def.GenerationType == ItemRolls.Prefix)
        {
            if (prefixes == SideLimit) return false;
            prefixes++;
        }
        else
        {
            if (suffixes == SideLimit) return false;
            suffixes++;
        }

        hashes.Add(def.Hash);
        families.UnionWith(def.Families);
        hasExclusive |= exclusive;
        return true;
    }
}
