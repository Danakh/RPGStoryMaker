using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

public sealed record InventoryEntry(string ItemId, int Quantity = 1, bool Equipped = false);

/// <summary>
/// A failed check or saving throw out of fights, held until the player decides whether Heroic Inspiration rerolls it
/// (<see cref="CharacterSheet.AskInspiration"/>): the action it answers (type and arguments), its result for the player and
/// for the GM in both languages, and the decision (null: none yet — confirming the roll keeps the failure).
/// </summary>
public sealed record HeldRoll(string Action, string DetailFr, string DetailEn, string ReportFr, string ReportEn, bool? Reroll = null);

/// <summary>
/// An item of the story that is not in the rules catalog (a sealed letter, a key, a magic amulet…), named by the GM.
/// No weight, no rules; <paramref name="Equipped"/> (worn, in hand) tells the GM whether it can work.
/// </summary>
public sealed record StoryItem(string Name, int Quantity = 1, bool Equipped = false);

/// <summary>What ends a timed effect at the latest, besides its minutes running out.</summary>
public enum EffectEnd
{
    /// <summary>The next Short Rest (a one-hour poison) — or Long Rest.</summary>
    Short,
    /// <summary>The next Long Rest (a poison of several hours).</summary>
    Long,
    /// <summary>Only a cure (the GM's end_condition, Lesser Restoration…): a disease, a curse.</summary>
    Cure,
    /// <summary>The next dawn.</summary>
    Dawn,
    /// <summary>Nothing but its time, or what ends its subject otherwise (a spell ended by a fight or a rest, a torch put out).</summary>
    Timer,
}

/// <summary>
/// One entry of the character's single clock of effects (<see cref="CharacterSheet.Effects"/>): what it is about
/// (<paramref name="Id"/>: "spell:&lt;id&gt;" for an active spell, "item:&lt;effect&gt;" for a consumable's effect,
/// "condition:&lt;Condition&gt;" for a condition inflicted outside fights or outlasting one, "light:&lt;item&gt;" for a burning
/// light source), the game time left and what ends it otherwise.
/// </summary>
/// <param name="Minutes">Game time left (<see cref="Game.Srd521Party.TimePasses"/>); null: no time limit.</param>
/// <param name="Started">Started since time last passed: the end of a scene counts half its time for it (maybe started at its very end).</param>
/// <param name="Source">What caused it, for the texts (a monster, a trap); null when the id says it all.</param>
public sealed record TimedEffect(string Id, EffectEnd EndsWith = EffectEnd.Timer, int? Minutes = null, bool Started = false, string? Source = null)
{
    public const string SpellPrefix = "spell:", ItemPrefix = "item:", ConditionPrefix = "condition:", LightPrefix = "light:", AbilityPrefix = "ability:", CursePrefix = "curse:";

    /// <summary>
    /// A poison the character is under (<see cref="Characters.Poisons"/>, "poison:&lt;item id&gt;"): it lasts while the
    /// character has the Poisoned condition; <see cref="DelayedPoisonPrefix"/> for one that does nothing yet (Midnight Tears).
    /// </summary>
    public const string PoisonPrefix = "poison:", DelayedPoisonPrefix = "poison-delayed:";

    /// <summary>A counter some effects keep: the successful saves already made against a poison (Pale Tincture: 7 end it).</summary>
    public int Count { get; init; }

    /// <summary>
    /// A sleep (an Unconscious entry): it ends when the character takes damage or is shaken awake (the brass dragon's Sleep
    /// Breath). A poison's sleep says it through its poison instead (<see cref="Characters.Poisons.SleepingFrom"/>).
    /// </summary>
    public bool Wakes { get; init; }

    /// <summary>A curse (<see cref="Characters.Curses"/>): only a cure ends it.</summary>
    public static string OfCurse(string curseId) => CursePrefix + curseId;

    /// <summary>A class ability active outside fights ("ability:wild-shape", "ability:rage").</summary>
    public static string OfAbility(string abilityId) => AbilityPrefix + abilityId;

    public static string OfSpell(string spellId) => SpellPrefix + spellId;
    public static string OfItem(string effect) => ItemPrefix + effect;
    public static string Of(Condition condition) => ConditionPrefix + condition;
    public static string OfLight(string itemId) => LightPrefix + itemId;

    /// <summary>The part of the id after <paramref name="prefix"/>, or null when the effect is of another kind.</summary>
    public string? Subject(string prefix) => Id.StartsWith(prefix, StringComparison.Ordinal) ? Id[prefix.Length..] : null;

    /// <summary>The condition of a "condition:" effect.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Condition? Condition => Subject(ConditionPrefix) is { } name && Enum.TryParse<Condition>(name, out var condition) ? condition : null;
}

/// <summary>Older form of a lasting condition (sheets before <see cref="CharacterSheet.CurrentVersion"/> 2), read by <see cref="CharacterSheet.Upgraded"/>.</summary>
public sealed record LegacyLastingCondition(Condition Condition, EffectEnd EndsWith, int? Minutes = null);

/// <summary>
/// The pronouns of a character, chosen at creation: without them the GM guessed from the name and mixed « il » and « elle »
/// for the same companion (Claude Haiku's bench, 2026-11-20). The game's own terms, not the SRD's.
/// </summary>
public enum Pronouns
{
    Unstated,
    She,
    He,
    They,
}

public static class PronounsText
{
    /// <summary>"elle (accords au féminin)", "she/her"; null when unstated.</summary>
    public static Rpg.Localization.LocalizedText? Label(Pronouns pronouns) => pronouns switch
    {
        Pronouns.She => new("elle (accords au féminin)", "she/her"),
        Pronouns.He => new("il (accords au masculin)", "he/him"),
        Pronouns.They => new("iel (accords neutres)", "they/them"),
        _ => null,
    };
}

/// <summary>
/// Persisted state of a player character: identity, the player's decisions and mutable state (HP, inventory, conditions).
/// Everything derivable (modifiers, AC, proficiencies…) is computed by <see cref="CharacterEvaluator"/>, never stored.
/// </summary>
public sealed record CharacterSheet
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>How the GM speaks of the character (French agreements); <see cref="Pronouns.Unstated"/> for older sheets and recruits.</summary>
    public Pronouns Pronouns { get; init; }
    /// <summary>Where the hero comes from, chosen at creation; null on older sheets, pregenerated characters and recruits.</summary>
    public Rpg.Game.Rules.HeroOrigin? Origin { get; init; }
    public required string SpeciesId { get; init; }
    public required string BackgroundId { get; init; }
    /// <summary>The initial class: every level goes to it unless a level's class choice says otherwise (<see cref="ClassChoiceId"/>).</summary>
    public required string ClassId { get; init; }
    /// <summary>The character level (all classes together).</summary>
    public int Level { get; init; } = 1;
    public int Experience { get; init; }

    /// <summary>
    /// Multiclassing allowed: when the character gains a level (from 2), its class is a pending choice among the classes they
    /// qualify for. Off for the pregenerated characters, the recruits and older sheets: every level goes to the initial class.
    /// </summary>
    public bool Multiclassing { get; init; }

    /// <summary>The choice holding the class of character level <paramref name="level"/> (2 and more): a class id.</summary>
    public static string ClassChoiceId(int level) => $"advancement.level{level}";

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

    /// <summary>
    /// Version of the sheet's shape and rules (<see cref="CurrentVersion"/>): 0 = written before the weapons in hand were
    /// tracked, 1 = before the single clock of effects. Older sheets are brought up to date on load (<see cref="Equipment.Upgrade"/>).
    /// </summary>
    public int SheetVersion { get; init; }

    /// <summary>2: one clock of effects (<see cref="Effects"/>) instead of effectMinutes + lastingConditions.</summary>
    public const int CurrentVersion = 2;

    /// <summary>Former name of <see cref="SheetVersion"/>, only read.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("equipmentVersion")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyEquipmentVersion { get; init; }

    /// <summary>Timers of sheets before version 2 (spell id or "item:&lt;effect&gt;" → minutes), only read.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("effectMinutes")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, int>? LegacyEffectMinutes { get; init; }

    /// <summary>Lasting conditions of sheets before version 2, only read.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("lastingConditions")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LegacyLastingCondition>? LegacyLastingConditions { get; init; }
    public IReadOnlyList<StoryItem> StoryItems { get; init; } = [];

    /// <summary>
    /// Items the character set down where they are (a torch put down lit, see <see cref="Equipment.Drop"/>): picked up again
    /// there, left behind when the character goes elsewhere (<see cref="GroundPlace"/>).
    /// </summary>
    public IReadOnlyList<InventoryEntry> Ground { get; init; } = [];

    /// <summary>Id of the place (in the game's world) where <see cref="Ground"/> lies; null when unknown.</summary>
    public string? GroundPlace { get; init; }

    /// <summary>Ids of the lit light sources whose hood is lowered (a Hooded Lantern: <see cref="Definitions.LightEmission.Hooded"/>).</summary>
    public IReadOnlyList<string> HoodsLowered { get; init; } = [];
    public Money Purse { get; init; }

    public int CurrentHitPoints { get; init; }
    public int TemporaryHitPoints { get; init; }
    /// <summary>How much an effect reduced the Hit Point maximum (a wight's Life Drain); it returns to normal with a Long Rest.</summary>
    public int HitPointMaximumReduction { get; init; }

    /// <summary>A curse (a mummy's Rotting Fist) keeps the character from regaining Hit Points.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CannotRegainHitPoints => Effects.Any(e => e.Id == TimedEffect.OfCurse(Curses.MummyRot));

    /// <summary>The character died (third failed Death Saving Throw…): their game is over.</summary>
    public bool Dead { get; init; }

    /// <summary>
    /// Game minutes since the character died, counted on the game clock (<see cref="Magic.Resurrection.Age"/>); null when alive,
    /// and for a body dead before the clock was kept (a save of an older format): too old to be brought back.
    /// </summary>
    public int? MinutesDead { get; init; }

    /// <summary>Gentle Repose on the body: minutes left during which <see cref="MinutesDead"/> does not advance.</summary>
    public int PreservedMinutes { get; init; }

    /// <summary>Raise Dead's penalty to D20 Tests (4 at first, 1 less per Long Rest); 0 normally.</summary>
    public int D20Penalty { get; init; }

    /// <summary>Wish's stress (<c>Magic.Wish</c>): the 33 percent chance was unlucky — this character can never cast Wish again.</summary>
    public bool WishExhausted { get; init; }

    /// <summary>
    /// The monster the character turned into (a lycanthrope's curse at 0 Hit Points): they are now under the GM's control,
    /// lost to the party like a dead character (<see cref="Dead"/> is true as well); null otherwise.
    /// </summary>
    public string? BecameMonster { get; init; }

    /// <summary>
    /// Heroic Inspiration (one at most): given by the GM or Human Resourceful (each Long Rest); the engine spends it to reroll
    /// the character's next failed ability check or saving throw.
    /// </summary>
    public bool HeroicInspiration { get; init; }

    /// <summary>
    /// The player keeps their Heroic Inspiration for later: the engine does not spend it on the next failed roll (default:
    /// it does). A preference of the player, set from the sheet (command "inspiration"), in or out of fights.
    /// </summary>
    public bool KeepInspiration { get; init; }

    /// <summary>
    /// Out of fights, a failed check or saving throw that Heroic Inspiration could reroll waits for the player's choice
    /// (<see cref="HeldRoll"/>) instead of being rerolled at once; in fights the engine spends it as without this preference
    /// (a fight is not stopped). Ignored while <see cref="KeepInspiration"/>.
    /// </summary>
    public bool AskInspiration { get; init; }

    /// <summary>
    /// How the player wants this character's Reactions taken in fights, by Reaction (<see cref="ReactionSettings"/>): never (−1), always (0), asked each time (−2) or
    /// from a threshold; null or absent: the engine judges.
    /// </summary>
    public IReadOnlyDictionary<string, int>? Reactions { get; init; }

    /// <summary>Wild Shape taken outside a fight: the Beast's monster id (its time on the clock, "ability:wild-shape"); null otherwise.</summary>
    public string? WildShapeForm { get; init; }

    /// <summary>A Rage begun outside a fight (10 minutes on the clock, "ability:rage"): Advantage on Strength checks and saves; it goes on in the next fight.</summary>
    public bool Raging { get; init; }

    /// <summary>Pact of the Blade: the item id of the weapon the Warlock is bonded with; null without a bond.</summary>
    public string? PactWeapon { get; init; }

    /// <summary>The pact weapon was conjured: it disappears when the bond ends.</summary>
    public bool PactWeaponConjured { get; init; }

    /// <summary>A failed roll held for the player's choice (reroll with Heroic Inspiration or not); null otherwise.</summary>
    public HeldRoll? HeldRoll { get; init; }

    /// <summary>Memorize Spell: a Short Rest was just finished, a prepared spell can be replaced (until done, skipped or a Long Rest).</summary>
    public bool MemorizeSpellReady { get; init; }

    /// <summary>A level was just gained: one spell, cantrip or Metamagic option can be replaced (until done or skipped).</summary>
    public bool LevelUpReplacementReady { get; init; }

    /// <summary>Spells swapped in by a level-up replacement: exempt from the spell level of the choice they now stand in.</summary>
    public IReadOnlyList<string> ReplacedSpells { get; init; } = [];

    /// <summary>Hit Point Dice spent (Short Rests), regained by a Long Rest.</summary>
    public int ExpendedHitDice { get; init; }

    /// <summary>Overchannel (Evoker level 14): uses since the last Long Rest (the first is free, each next one costs more Necrotic damage).</summary>
    public int OverchannelUses { get; init; }

    /// <summary>Expended uses of limited-use features (e.g. "second-wind"), restored by rests.</summary>
    public IReadOnlyDictionary<string, int> ExpendedUses { get; init; } = new Dictionary<string, int>();

    /// <summary>Spells with a lasting effect (Mage Armor, Bless, Guidance…), by id; see <c>Magic.Spellcasting</c>.</summary>
    public IReadOnlyList<string> ActiveSpells { get; init; } = [];

    /// <summary>Spell slot level of the active spells cast with a higher-level slot (Aid, Spiritual Weapon, Spirit Guardians…), by id.</summary>
    public IReadOnlyDictionary<string, int> ActiveSpellSlots { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// Active spells another member of the party cast on this character (Bless, Shield of Faith, Aid…), by id → the caster's
    /// name: their Concentration is the caster's, not this character's (<c>Magic.Spellcasting.Receive</c>).
    /// </summary>
    public IReadOnlyDictionary<string, string> ReceivedSpells { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The Concentration spell the character keeps up on someone else (Shield of Faith on a companion), whose effect is not on
    /// this sheet; null when none (a Concentration spell on themselves is in <see cref="ActiveSpells"/>).
    /// </summary>
    public string? ConcentrationElsewhere { get; init; }

    /// <summary>A Bardic Inspiration die given by a member of the party ("d6"), spent on the next failed D20 Test it can turn; null when none.</summary>
    public string? BardicDie { get; init; }

    /// <summary>
    /// The character's single clock: every effect with a time limit or an end other than its subject's (active spells with a
    /// duration, consumables' effects, conditions inflicted outside fights or outlasting one, burning light sources). Counted
    /// down as time passes (<see cref="Game.Srd521Party.TimePasses"/>) and ended by rests (<see cref="Rests"/>).
    /// What an entry is about lives in <see cref="ActiveSpells"/> / <see cref="ItemEffects"/> / <see cref="ActiveConditions"/>:
    /// an entry whose subject is gone is forgotten (<see cref="WithoutStaleEffects"/>).
    /// </summary>
    public IReadOnlyList<TimedEffect> Effects { get; init; } = [];

    public TimedEffect? Effect(string id) => Effects.FirstOrDefault(e => e.Id == id);

    /// <summary>Game time left of the effect <paramref name="id"/>; null when it has none.</summary>
    public int? MinutesLeft(string id) => Effect(id)?.Minutes;

    /// <summary>The effect starts now (again: its time starts over).</summary>
    public CharacterSheet WithEffect(TimedEffect effect) =>
        this with { Effects = [.. Effects.Where(e => e.Id != effect.Id), effect with { Started = true }] };

    public CharacterSheet WithoutEffect(string id) => Effects.Any(e => e.Id == id) ? this with { Effects = Effects.Where(e => e.Id != id).ToList() } : this;

    /// <summary>True when <paramref name="condition"/> was inflicted outside fights or outlasts them (it has its entry in <see cref="Effects"/>).</summary>
    public bool Lasting(Condition condition) => Effects.Any(e => e.Id == TimedEffect.Of(condition));

    /// <summary>
    /// The condition, kept on the clock until <paramref name="end"/> or for <paramref name="minutes"/>. <paramref name="source"/>:
    /// a poison's entry, or another condition's (<see cref="TimedEffect.Of(Condition)"/>) for one that lasts only while that
    /// condition does (<see cref="WithoutUnheldConditions"/>); <paramref name="wakes"/>: a sleep (<see cref="TimedEffect.Wakes"/>).
    /// </summary>
    public CharacterSheet WithLastingCondition(Condition condition, EffectEnd end, int? minutes = null, string? source = null, bool wakes = false) =>
        (this with { ActiveConditions = ActiveConditions.Contains(condition) ? ActiveConditions : [.. ActiveConditions, condition] })
            .WithEffect(new TimedEffect(TimedEffect.Of(condition), end, minutes, Source: source) { Wakes = wakes });

    /// <summary>Asleep in a way that damage or a shake ends (<see cref="TimedEffect.Wakes"/>), not from a poison.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Slumbers => ActiveConditions.Contains(Condition.Unconscious) && Effect(TimedEffect.Of(Condition.Unconscious)) is { Wakes: true };

    /// <summary>
    /// Ends the conditions that last only while another one does ("while Poisoned, the target also has the Paralyzed
    /// condition": their entry's <see cref="TimedEffect.Source"/> is that condition's) once the character no longer has it.
    /// </summary>
    public CharacterSheet WithoutUnheldConditions()
    {
        var unheld = Effects.Where(e => e.Condition is not null && e.Source is { } source
            && new TimedEffect(source).Condition is { } holder && !ActiveConditions.Contains(holder)).ToList();
        if (unheld.Count == 0)
            return this;
        var ended = unheld.Select(e => e.Condition!.Value).ToHashSet();
        // An ended condition may hold another in turn.
        return (this with
        {
            Effects = Effects.Except(unheld).ToList(),
            ActiveConditions = ActiveConditions.Where(c => !ended.Contains(c)).ToList(),
        }).WithoutUnheldConditions();
    }

    /// <summary>Ends a condition and its entry on the clock.</summary>
    public CharacterSheet WithoutCondition(Condition condition) =>
        Poisons.Settle((this with { ActiveConditions = ActiveConditions.Where(c => c != condition).ToList() }).WithoutEffect(TimedEffect.Of(condition)));

    /// <summary>Forgets the entries whose subject ended otherwise (a spell ended by a fight, a condition cured, a light source no longer carried or set down).</summary>
    public CharacterSheet WithoutStaleEffects()
    {
        var kept = Effects.Where(e =>
            e.Subject(TimedEffect.SpellPrefix) is { } spell ? ActiveSpells.Contains(spell)
            : e.Subject(TimedEffect.ItemPrefix) is { } item ? ItemEffects.Contains(item)
            : e.Condition is { } condition ? ActiveConditions.Contains(condition)
            : e.Subject(TimedEffect.AbilityPrefix) is { } ability ? ability switch { "wild-shape" => WildShapeForm is not null, "rage" => Raging, _ => true }
            : e.Subject(TimedEffect.LightPrefix) is not { } light || Inventory.Concat(Ground).Any(i => i.ItemId == light)).ToList();
        return kept.Count == Effects.Count ? this : this with { Effects = kept };
    }

    /// <summary>A sheet of an older <see cref="SheetVersion"/> with its timers and lasting conditions moved to <see cref="Effects"/>.</summary>
    public CharacterSheet Upgraded()
    {
        var sheet = LegacyEquipmentVersion is { } version ? this with { SheetVersion = Math.Max(SheetVersion, version), LegacyEquipmentVersion = null } : this;
        if (sheet.LegacyEffectMinutes is null && sheet.LegacyLastingConditions is null)
            return sheet;
        var effects = sheet.Effects.ToList();
        foreach (var (key, minutes) in sheet.LegacyEffectMinutes ?? new Dictionary<string, int>())
            effects.Add(new TimedEffect(key.StartsWith(TimedEffect.ItemPrefix, StringComparison.Ordinal) ? key : TimedEffect.OfSpell(key), EffectEnd.Timer, minutes));
        foreach (var condition in sheet.LegacyLastingConditions ?? [])
            effects.Add(new TimedEffect(TimedEffect.Of(condition.Condition), condition.EndsWith, condition.Minutes));
        return (sheet with { Effects = effects.DistinctBy(e => e.Id).ToList(), LegacyEffectMinutes = null, LegacyLastingConditions = null }).WithoutStaleEffects();
    }

    /// <summary>
    /// Lasting effects of consumables used by the character, by item id: "antitoxin" (1 hour: ended by a rest),
    /// "basic-poison" (the weapon coated: ended by its hit, the end of a fight or a rest). See <see cref="Consumables"/>.
    /// </summary>
    public IReadOnlyList<string> ItemEffects { get; init; } = [];

    /// <summary>Uses already spent of the carried item with several uses (a Healer's Kit: 3 of 10), by item id.</summary>
    public IReadOnlyDictionary<string, int> ItemUsesSpent { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// What the character shot or threw during the fight going on, by item id (pieces of ammunition, weapons thrown): half the
    /// ammunition and every thrown weapon are recovered when the fight ends with the party holding the field
    /// (<see cref="Ammunition.Recover"/>).
    /// </summary>
    public IReadOnlyDictionary<string, int> SpentInFight { get; init; } = new Dictionary<string, int>();

    /// <summary>Penalties of weapons and armor eaten away by a monster, by item id (<see cref="Characters.Corrosion"/>).</summary>
    public IReadOnlyDictionary<string, int> Corrosion { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<Condition> ActiveConditions { get; init; } = [];

    public int ExhaustionLevel { get; init; }

    /// <summary>Exhaustion levels gained from suffocating (part of <see cref="ExhaustionLevel"/>): all removed when the character can breathe again.</summary>
    public int SuffocationExhaustion { get; init; }

    /// <summary>
    /// Days in a row without food on journeys (SRD "Malnutrition": past 5, 1 Exhaustion level a day, not removed by rest
    /// until the character eats); back to 0 when the character eats.
    /// </summary>
    public int DaysWithoutFood { get; init; }

    /// <summary>
    /// Exhaustion levels gained from dehydration (part of <see cref="ExhaustionLevel"/>, SRD "Dehydration"): no rest removes
    /// them; all go once the character drinks a full day's water.
    /// </summary>
    public int DehydrationExhaustion { get; init; }

    /// <summary>
    /// Damage a poison dealt that can't be healed while the character is Poisoned by it (Pale Tincture): it lowers the Hit
    /// Points the character can regain (<see cref="CharacterEvaluator"/> takes it off the maximum) until the poison ends.
    /// </summary>
    public int UnhealablePoisonDamage { get; init; }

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
