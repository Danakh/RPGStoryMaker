using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>What defeated monsters give (RULES.md, 5 and 8.1), in a fight or a hunt.</summary>
public static class Spoils
{
    /// <summary>One monster in this many leaves its card.</summary>
    public const int CardOdds = 1000;

    /// <summary>XP of one of <paramref name="members"/>: half for a monster 10 levels below them, nothing at 20.</summary>
    public static int Share(int level, IEnumerable<MonsterStats> defeated, int members) =>
        defeated.Sum(m => level - m.Level >= 20 ? 0 : level - m.Level >= 10 ? m.Experience / 2 : m.Experience) / members;

    /// <summary>What a person brought down leaves: their equipment and, when an Outlaw dies, their Soul Card.</summary>
    public static IEnumerable<string> Left(FallenPerson person, bool killed) =>
        [.. CharacterBuilder.Equipment(person.Person), .. killed && person.Outlawed ? [Catalog.OutlawCardPrefix + Ranks.Of(person.Person.Level)] : Array.Empty<string>()];

    /// <summary>Drops, rare drops, monster cards and charges, picked up by <paramref name="bearer"/>.</summary>
    /// <param name="butchery">Fine Butchery in the party: rare drops that are food fall twice as often.</param>
    public static (CharacterSheet Bearer, IReadOnlyList<(ItemDefinition Item, int Quantity)> Loot) Collect(CharacterSheet bearer, IReadOnlyList<MonsterStats> defeated, IRandomSource random, bool butchery = false)
    {
        var loot = Draw(defeated, random, butchery);
        foreach (var (item, quantity) in loot)
            bearer = bearer.Receive(item.Id, quantity);
        return (Charge(bearer, defeated), loot);
    }

    /// <summary>The mana stone takes the charges of each monster (<see cref="MonsterStats.Charges"/>).</summary>
    public static CharacterSheet Charge(CharacterSheet bearer, IReadOnlyList<MonsterStats> defeated) =>
        bearer.ManaStone is { } charges ? bearer with { ManaStone = charges + defeated.Sum(m => m.Charges) } : bearer;

    /// <summary>What monsters leave, before anyone picks it up.</summary>
    public static IReadOnlyList<(ItemDefinition Item, int Quantity)> Draw(IReadOnlyList<MonsterStats> defeated, IRandomSource random, bool butchery = false)
    {
        var loot = new Dictionary<string, int>();
        foreach (var monster in defeated)
        {
            if (monster.Drop is { } drop)
                loot[drop] = loot.GetValueOrDefault(drop) + 1;
            // A dead labyrinth may leave the orb that founds an altar.
            if (monster.Guardian && random.NextInt(1, 10) >= 6)
                loot["altar-orb"] = 1;
            int luck = random.NextInt(1, 100);
            // A card falls once in CardOdds: on 1 of the d100, then on 1 of a second die.
            if (luck == 1 && random.NextInt(1, CardOdds / 100) == 1)
                loot[Catalog.BlankCardPrefix + monster.Species.Id] = loot.GetValueOrDefault(Catalog.BlankCardPrefix + monster.Species.Id) + 1;
            else if (luck > 1 && monster.Species.RareDrop is { } rare && luck <= monster.Species.RareUpTo * (butchery && Catalog.Instance.Item(rare).Food ? 2 : 1))
                loot[rare] = loot.GetValueOrDefault(rare) + 1;
        }
        return [.. loot.Select(i => (Catalog.Instance.Item(i.Key), i.Value))];
    }

    /// <summary>
    /// Shares the loot out among the carriers, the first first, as far as their Item Box or bag holds it; returns what nobody had room
    /// for and is left behind.
    /// </summary>
    public static IReadOnlyList<(ItemDefinition Item, int Quantity)> Stow(IReadOnlyList<HitloawCharacter> carriers, IReadOnlyList<(ItemDefinition Item, int Quantity)> loot)
    {
        var left = new List<(ItemDefinition, int)>();
        foreach (var (item, quantity) in loot)
        {
            int rest = quantity;
            foreach (var carrier in carriers.Where(_ => rest > 0))
            {
                int taken = Math.Min(rest, carrier.Stats.Room(item.Id));
                if (taken > 0)
                    (carrier.Sheet, rest) = (carrier.Sheet.Receive(item.Id, taken), rest - taken);
            }
            if (rest > 0)
                left.Add((item, rest));
        }
        return left;
    }


    public static string Text(IReadOnlyList<(ItemDefinition Item, int Quantity)> loot, Language l) => string.Join(", ", loot.Select(i => $"{i.Item.Name[l]} × {i.Quantity}"));
}
