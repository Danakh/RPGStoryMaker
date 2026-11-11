using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

public sealed record InventoryEntry(string ItemId, int Quantity = 1, bool Equipped = false);

/// <summary>
/// An item of the story that is not in the rules catalog (a sealed letter, a key, a magic amulet…), named by the GM.
/// No weight, no rules; <paramref name="Equipped"/> (worn, in hand) tells the GM whether it can work.
/// </summary>
public sealed record StoryItem(string Name, int Quantity = 1, bool Equipped = false);

/// <summary>What ends a condition inflicted outside fights at the latest.</summary>
public enum ConditionEnd
{
    /// <summary>The next Short Rest (a one-hour poison) — or Long Rest.</summary>
    Short,
    /// <summary>The next Long Rest (a poison of several hours).</summary>
    Long,
    /// <summary>Only a cure (the GM's end_condition, Lesser Restoration…): a disease, a curse.</summary>
    Cure,
}

/// <summary>A condition inflicted outside fights and what ends it at the latest.</summary>
/// <param name="Minutes">Game time left before it wears off (<see cref="Game.Srd521PlayerCharacter.TimePasses"/>: a one-hour poison ends
/// after an hour even without a rest); null: only the rest or cure ends it (older saves).</param>
public sealed record LastingCondition(Condition Condition, ConditionEnd EndsWith, int? Minutes = null);

/// <summary>
/// Persisted state of a player character: identity, the player's decisions and mutable state (HP, inventory, conditions).
/// Everything derivable (modifiers, AC, proficiencies…) is computed by <see cref="CharacterEvaluator"/>, never stored.
/// </summary>
public sealed record CharacterSheet
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string SpeciesId { get; init; }
    public required string BackgroundId { get; init; }
    public required string ClassId { get; init; }
    public int Level { get; init; } = 1;
    public int Experience { get; init; }

    /// <summary>Only for species offering several sizes (Human).</summary>
    public Size? Size { get; init; }

    /// <summary>Scores from the generation method, before background increases.</summary>
    public required AbilityScores BaseAbilityScores { get; init; }

    /// <summary>Background increases: +2/+1 or +1/+1/+1 among the background's three abilities.</summary>
    public IReadOnlyDictionary<Ability, int> AbilityIncreases { get; init; } = new Dictionary<Ability, int>();

    /// <summary>Selected option ids for every choice, keyed by the grant's ChoiceId.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Choices { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Carried items; <see cref="InventoryEntry.Equipped"/> = worn or in hand (see <see cref="Equipment"/>).</summary>
    public IReadOnlyList<InventoryEntry> Inventory { get; init; } = [];

    /// <summary>0 for sheets written before the weapons in hand were tracked (see <see cref="Equipment.Upgrade"/>).</summary>
    public int EquipmentVersion { get; init; }
    public IReadOnlyList<StoryItem> StoryItems { get; init; } = [];

    /// <summary>
    /// Items the character set down where they are (a torch put down lit, see <see cref="Equipment.Drop"/>): picked up again
    /// there, left behind when the character goes elsewhere (<see cref="GroundPlace"/>).
    /// </summary>
    public IReadOnlyList<InventoryEntry> Ground { get; init; } = [];

    /// <summary>Id of the place (in the game's world) where <see cref="Ground"/> lies; null when unknown.</summary>
    public string? GroundPlace { get; init; }
    public Money Purse { get; init; }

    public int CurrentHitPoints { get; init; }
    public int TemporaryHitPoints { get; init; }

    /// <summary>The character died (third failed Death Saving Throw…): their game is over.</summary>
    public bool Dead { get; init; }

    /// <summary>
    /// Heroic Inspiration (one at most): given by the GM or Human Resourceful (each Long Rest); the engine spends it to reroll
    /// the character's next failed ability check or saving throw.
    /// </summary>
    public bool HeroicInspiration { get; init; }

    /// <summary>Memorize Spell: a Short Rest was just finished, a prepared spell can be replaced (until done, skipped or a Long Rest).</summary>
    public bool MemorizeSpellReady { get; init; }

    /// <summary>Hit Point Dice spent (Short Rests), regained by a Long Rest.</summary>
    public int ExpendedHitDice { get; init; }

    /// <summary>Expended uses of limited-use features (e.g. "second-wind"), restored by rests.</summary>
    public IReadOnlyDictionary<string, int> ExpendedUses { get; init; } = new Dictionary<string, int>();

    /// <summary>Spells with a lasting effect (Mage Armor, Bless, Guidance…), by id; see <c>Magic.Spellcasting</c>.</summary>
    public IReadOnlyList<string> ActiveSpells { get; init; } = [];

    /// <summary>Spell slot level of the active spells cast with a higher-level slot (Aid, Spiritual Weapon, Spirit Guardians…), by id.</summary>
    public IReadOnlyDictionary<string, int> ActiveSpellSlots { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// Game time left, in minutes, of the timed effects: active spells by id (Mage Armor: 8 hours), consumables' effects by
    /// "item:&lt;effect&gt;" (Antitoxin: 1 hour). Counted down as time passes (<see cref="Game.Srd521PlayerCharacter.TimePasses"/>);
    /// an effect missing here lasts until what ends it otherwise (a rest, the end of a fight).
    /// </summary>
    public IReadOnlyDictionary<string, int> EffectMinutes { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// Keys of <see cref="EffectMinutes"/> (and "condition:&lt;condition&gt;" for <see cref="LastingConditions"/>) started since
    /// time last passed: the end of a scene counts half its time for them (cast during the scene, maybe at its very end).
    /// </summary>
    public IReadOnlyList<string> StartedEffects { get; init; } = [];

    /// <summary>The effect of <paramref name="key"/> starts now (<see cref="StartedEffects"/>).</summary>
    public CharacterSheet Started(string key) => StartedEffects.Contains(key) ? this : this with { StartedEffects = [.. StartedEffects, key] };

    /// <summary>
    /// Lasting effects of consumables used by the character, by item id: "antitoxin" (1 hour: ended by a rest),
    /// "basic-poison" (the weapon coated: ended by its hit, the end of a fight or a rest). See <see cref="Consumables"/>.
    /// </summary>
    public IReadOnlyList<string> ItemEffects { get; init; } = [];

    /// <summary>Uses already spent of the carried item with several uses (a Healer's Kit: 3 of 10), by item id.</summary>
    public IReadOnlyDictionary<string, int> ItemUsesSpent { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<Condition> ActiveConditions { get; init; } = [];

    /// <summary>
    /// Conditions inflicted outside fights (a trap's poison, a net…) with the rest that ends them at the latest; they are also
    /// in <see cref="ActiveConditions"/>. The GM may end them earlier (end_condition).
    /// </summary>
    public IReadOnlyList<LastingCondition> LastingConditions { get; init; } = [];
    public int ExhaustionLevel { get; init; }

    /// <summary>Exhaustion levels gained from suffocating (part of <see cref="ExhaustionLevel"/>): all removed when the character can breathe again.</summary>
    public int SuffocationExhaustion { get; init; }

    public ConditionState Conditions => new()
    {
        Active = ActiveConditions.ToHashSet(),
        ExhaustionLevel = ExhaustionLevel,
    };

    public CharacterSheet WithConditions(ConditionState state) => this with
    {
        ActiveConditions = state.Active.Order().ToList(),
        ExhaustionLevel = state.ExhaustionLevel,
    };

    public CharacterSheet WithExpendedUse(string featureId, int count = 1)
    {
        var uses = new Dictionary<string, int>(ExpendedUses) { [featureId] = ExpendedUses.GetValueOrDefault(featureId) + count };
        return this with { ExpendedUses = uses };
    }

    public CharacterSheet WithChoice(string choiceId, IReadOnlyList<string> selection)
    {
        var choices = new Dictionary<string, IReadOnlyList<string>>(Choices) { [choiceId] = selection };
        return this with { Choices = choices };
    }
}

/// <summary>JSON format of character sheets, shared by every store (character files, game saves).</summary>
public static class CharacterSheetJson
{
    public static System.Text.Json.JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
    };
}
