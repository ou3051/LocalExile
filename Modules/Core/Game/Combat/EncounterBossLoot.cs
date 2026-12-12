using System.Runtime.CompilerServices;
using GameServer.Core.Protocol.Instance;

public static partial class Game
{
    /// <summary>Identifies bosses whose dedicated rewards are supplied by a content module.</summary>
    public static readonly GameEvent<Func<Player, string, bool>> EncounterBossLootSources = new();

    /// <summary>Contributes rewards or suppresses the native table for an encounter with a dedicated loot pool.</summary>
    public static readonly GameEvent<Action<DropRoll>> EncounterBossRewards = new();

    /// <summary>Finishes encounter-specific rewards after the dedicated pool and its suppliers have rolled.</summary>
    public static readonly GameEvent<Action<Player, string, List<ItemDrops.Drop>>> EncounterBossLootReady = new();

    static readonly ConditionalWeakTable<DropDataProvider.Snapshot, HashSet<string>> EncounterBossIds = new();

    static bool HasDedicatedBossLoot(Player player, MonsterCatalog.Variety boss, DropDataProvider.Snapshot data)
    {
        if (KingInMists.IsBoss3(boss) || UsesSirusEncounterLoot(player, boss) || BeyondCatalog.IsBoss(boss)
            || EncounterBossIds.GetValue(data, static snapshot =>
                snapshot.BossItems.Values.Select(row => row.BossId).ToHashSet(StringComparer.Ordinal)).Contains(boss.Id))
            return true;
        foreach (var (owner, source) in EncounterBossLootSources.Subscribers(player))
        {
            bool matches = false;
            if (GameEventOwners.Guard(owner, nameof(EncounterBossLootSources), () => matches = source(player, boss.Id)) && matches)
                return true;
        }
        return false;
    }

    static bool UsesSirusEncounterLoot(Player player, MonsterCatalog.Variety boss) =>
        player.Layout.Id == Sirus.Area && boss.Id == Sirus.Body;

    static IReadOnlyList<ItemDrops.Drop> RollDedicatedBossLoot(Player player, SpawnedMonster monster,
        MonsterCatalog.Variety boss, (int X, int Y) at, Random rng, DropDataProvider.Snapshot data, bool award)
    {
        var roll = new DropRoll(player, ModMonster(monster, at));
        if (BeyondCatalog.IsBoss(boss)) MapBeyond.AddBossTaintedDrops(roll, rng);
        foreach (var (owner, supplier) in EncounterBossRewards.Subscribers(player))
            GameEventOwners.Guard(owner, nameof(EncounterBossRewards), () => supplier(roll));

        var dropper = DropsFor(player);
        List<ItemDrops.Drop> drops = [];
        bool king = KingInMists.IsBoss3(boss);
        if (king)
        {
            drops.AddRange(dropper.KingInMists(monster.Level, rng));
            if (KingInMists.RollRitualCorpse(monster.Level, rng) is { } corpse) drops.Add(corpse);
        }
        if (!roll.Cancel)
        {
            drops.AddRange(dropper.EncounterJewels(boss.Id, monster.Level, rng, data));
            if (UsesSirusEncounterLoot(player, boss))
                drops.AddRange(Sirus.Rewards(player, monster));
            else if (!king && !boss.Id.StartsWith("Metadata/Monsters/LeagueHarvest/", StringComparison.Ordinal))
                drops.AddRange(dropper.BossDrops(boss.Id, monster.Level, rng, data));
        }

        drops.AddRange(ModStacks(player, roll));
        int rarity = roll.RolledItems.Count == 0 ? 0 : IncreasedItemRarity(player, monster);
        drops = ModdedDrops(player, roll, drops, monster.Level, monster.Rarity, rarity,
            LeagueFor(player).Rules.EquipmentRarityMultiplier, rng);
        drops.AddRange(MadeDrops(player, roll));
        foreach (var (owner, finish) in EncounterBossLootReady.Subscribers(player))
            GameEventOwners.Guard(owner, nameof(EncounterBossLootReady), () => finish(player, boss.Id, drops));
        if (award) roll.Award();
        return ItemDrops.Stacked(drops);
    }
}
