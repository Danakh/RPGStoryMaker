using System.Text;
using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>An SRD 5.2.1 character in a game: resolves the GM's system actions against its <see cref="CharacterSheet"/>.</summary>
public sealed class Srd521PlayerCharacter(CharacterSheet sheet, RulesCatalog catalog) : IPlayerCharacter
{
    public CharacterSheet Sheet { get; private set; } = sheet;

    public string Name => Sheet.Name;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Sheet, CharacterSheetJson.Options);

    /// <summary>Called by an encounter when it ends.</summary>
    internal void Update(CharacterSheet sheet) => Sheet = sheet;

    private CharacterStats Stats()
    {
        var evaluation = CharacterEvaluator.Evaluate(Sheet, catalog);
        if (evaluation.Stats is null || evaluation.Errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Fiche de {Sheet.Name} invalide : {string.Join(" ", evaluation.Errors.Select(e => e[l]))}",
                $"Invalid character sheet for {Sheet.Name}: {string.Join(" ", evaluation.Errors.Select(e => e[l]))}")));
        return evaluation.Stats;
    }

    public LocalizedText Describe()
    {
        var stats = Stats();
        return LocalizedText.Create(l =>
        {
            var sb = new StringBuilder();
            sb.AppendLine(l.Pick(
                $"{Sheet.Name} — {stats.Species.Name[l]}, {stats.Class.Name[l]} niveau {Sheet.Level}, historique {stats.Background.Name[l]}. PX : {Sheet.Experience}.",
                $"{Sheet.Name} — {stats.Species.Name[l]}, level {Sheet.Level} {stats.Class.Name[l]}, {stats.Background.Name[l]} background. XP: {Sheet.Experience}."));
            sb.AppendLine(l.Pick("PV ", "HP ") + $"{Sheet.CurrentHitPoints}/{stats.MaxHitPoints}"
                + l.Pick(", CA ", ", AC ") + stats.ArmorClass.Total
                + l.Pick(", Vitesse ", ", Speed ") + RulesText.Distance(stats.Speed, l)
                + l.Pick(", Bonus de maîtrise ", ", Proficiency Bonus ") + RulesText.Signed(stats.ProficiencyBonus)
                + l.Pick(", Perception passive ", ", Passive Perception ") + stats.PassivePerception
                + (stats.Darkvision > 0 ? l.Pick(", Vision dans le noir ", ", Darkvision ") + RulesText.Distance(stats.Darkvision, l) : "") + ".");
            sb.AppendLine(l.Pick("Caractéristiques : ", "Abilities: ") + string.Join(", ", AbilityScores.All.Select(a =>
                $"{RulesText.Abbreviation(a)[l]} {stats.Abilities[a]} ({RulesText.Signed(stats.AbilityModifier(a))})")));
            sb.AppendLine(l.Pick("Jets de sauvegarde maîtrisés : ", "Proficient saving throws: ") + string.Join(", ", stats.SavingThrowProficiencies.Order().Select(a =>
                $"{RulesText.Name(a)[l]} {RulesText.Signed(stats.SavingThrowModifier(a))}")));
            sb.AppendLine(l.Pick("Compétences maîtrisées : ", "Proficient skills: ") + string.Join(", ", stats.SkillProficiencies.Order().Select(s =>
                $"{RulesText.Name(s)[l]} {RulesText.Signed(stats.SkillModifier(s))}")));
            sb.AppendLine(l.Pick("Langues : ", "Languages: ") + string.Join(", ", stats.Languages.Order().Select(id =>
                catalog.Languages.TryGetValue(id, out var language) ? language.Name[l] : id)));

            var conditions = Sheet.ActiveConditions.Select(c => RulesText.Name(c)[l]).ToList();
            if (Sheet.ExhaustionLevel > 0)
                conditions.Add($"{RulesText.Exhaustion[l]} {Sheet.ExhaustionLevel}");
            sb.AppendLine(l.Pick("États : ", "Conditions: ") + (conditions.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", conditions)));

            var items = Sheet.Inventory.Select(e => ItemLabel(e, l)).Concat(Sheet.StoryItems.Select(i => Quantity(i.Name, i.Quantity))).ToList();
            sb.AppendLine(l.Pick("Équipement : ", "Equipment: ") + (items.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", items)));
            sb.AppendLine(l.Pick("Bourse : ", "Purse: ") + Sheet.Purse.Format(l));
            if (stats.Spells.Count > 0)
                sb.AppendLine(SpellsLine(stats, l));
            sb.AppendLine(l.Pick("Dés de vie : ", "Hit Point Dice: ") + $"{stats.RemainingHitDice}/{stats.MaxHitDice} (d{stats.HitDie})"
                + string.Concat(stats.LimitedUses.Select(f => $", {f.Name[l]} {stats.RemainingUses(f)}/{f.Maximum}")) + ".");
            sb.Append(l.Pick("Traits et aptitudes : ", "Traits and features: ") + string.Join(", ", stats.Features.Select(f => f.Name[l]).Distinct()));
            return sb.ToString();
        });
    }

    /// <summary>"Sorts (Sagesse, DD 13, attaque +5) : sorts mineurs … ; niveau 1 … ; emplacements du niveau 1 : 2/2."</summary>
    private static string SpellsLine(CharacterStats stats, Language l)
    {
        var groups = stats.Spells.GroupBy(s => s.Ability).Select(g =>
        {
            var cantrips = g.Where(s => s.Spell.IsCantrip).Select(s => s.Spell.Name[l]).ToList();
            var spells = g.Where(s => !s.Spell.IsCantrip).Select(s => s.Spell.Name[l]
                + (s.FreeCastId is { } id ? l.Pick($" (gratuit {stats.RemainingUses(stats.FreeCasts.Single(f => f.Id == id))}/1)", $" (free {stats.RemainingUses(stats.FreeCasts.Single(f => f.Id == id))}/1)") : "")).ToList();
            var parts = new List<string>();
            if (cantrips.Count > 0)
                parts.Add(l.Pick("sorts mineurs ", "cantrips ") + string.Join(", ", cantrips));
            if (spells.Count > 0)
                parts.Add(l.Pick("niveau 1 ", "level 1 ") + string.Join(", ", spells));
            return l.Pick($"({RulesText.Name(g.Key)[l]}, DD {stats.SpellSaveDc(g.Key)}, attaque {RulesText.Signed(stats.SpellAttackBonus(g.Key))}) ",
                $"({RulesText.Name(g.Key)[l]}, DC {stats.SpellSaveDc(g.Key)}, attack {RulesText.Signed(stats.SpellAttackBonus(g.Key))}) ") + string.Join(" ; ", parts);
        });
        var slots = stats.SpellSlots.Select((s, i) => l.Pick($"emplacements du niveau {i + 1} : {stats.RemainingUses(s)}/{s.Maximum}", $"level {i + 1} slots: {stats.RemainingUses(s)}/{s.Maximum}"));
        return l.Pick("Sorts : ", "Spells: ") + string.Join(" | ", groups) + string.Concat(slots.Select(s => " | " + s)) + ".";
    }

    public CharacterView View()
    {
        var stats = Stats();
        static LocalizedText T(string fr, string en) => new(fr, en);
        static LocalizedText Text(string value) => LocalizedText.Invariant(value);

        var subtitle = LocalizedText.Create(l => l.Pick(
            $"{stats.Species.Name[l]}, {stats.Class.Name[l]} niveau {Sheet.Level} — historique {stats.Background.Name[l]} — {Sheet.Experience} PX",
            $"{stats.Species.Name[l]}, level {Sheet.Level} {stats.Class.Name[l]} — {stats.Background.Name[l]} background — {Sheet.Experience} XP"));

        var gauges = new List<Gauge> { new(T("Points de vie", "Hit Points"), Sheet.CurrentHitPoints, stats.MaxHitPoints) };
        if (Sheet.TemporaryHitPoints > 0)
            gauges.Add(new(T("Points de vie temporaires", "Temporary Hit Points"), Sheet.TemporaryHitPoints, Sheet.TemporaryHitPoints));
        gauges.Add(new(LocalizedText.Create(l => l.Pick($"Dés de vie (d{stats.HitDie})", $"Hit Point Dice (d{stats.HitDie})")), stats.RemainingHitDice, stats.MaxHitDice));
        gauges.AddRange(stats.LimitedUses.Select(f => new Gauge(f.Name, stats.RemainingUses(f), f.Maximum)));

        var statTiles = new List<SheetEntry>
        {
            new(T("CA", "AC"), Text(stats.ArmorClass.Total.ToString()),
                LocalizedText.Create(l => string.Join(", ", stats.ArmorClass.Parts.Select(p => $"{p.Source[l]} {p.Value}")))),
            new(T("Vitesse", "Speed"), LocalizedText.Create(l => RulesText.Distance(stats.Speed, l))),
            new(T("Initiative", "Initiative"), Text(RulesText.Signed(stats.InitiativeModifier))),
            new(T("Bonus de maîtrise", "Proficiency Bonus"), Text(RulesText.Signed(stats.ProficiencyBonus))),
            new(T("Perception passive", "Passive Perception"), Text(stats.PassivePerception.ToString())),
        };
        if (stats.Darkvision > 0)
            statTiles.Add(new(T("Vision dans le noir", "Darkvision"), LocalizedText.Create(l => RulesText.Distance(stats.Darkvision, l))));
        if (stats.Spells.Count > 0)
        {
            var main = stats.SpellcastingAbilities.Values.Cast<Ability?>().FirstOrDefault() ?? stats.Spells[0].Ability;
            statTiles.Add(new(T("DD des sorts", "Spell save DC"), Text(stats.SpellSaveDc(main).ToString()), RulesText.Name(main)));
            statTiles.Add(new(T("Attaque des sorts", "Spell attack"), Text(RulesText.Signed(stats.SpellAttackBonus(main))), RulesText.Name(main)));
        }

        var abilities = AbilityScores.All.Select(a =>
        {
            bool proficient = stats.SavingThrowProficiencies.Contains(a);
            return new SheetEntry(RulesText.Name(a), Text($"{stats.Abilities[a]} ({RulesText.Signed(stats.AbilityModifier(a))})"),
                LocalizedText.Create(l => l.Pick("Jet de sauvegarde ", "Saving throw ") + RulesText.Signed(stats.SavingThrowModifier(a))
                    + (proficient ? l.Pick(" (maîtrise)", " (proficient)") : "")));
        }).ToList();

        var skills = Skills.All.OrderBy(s => RulesText.Name(s).French).Select(s => new SheetEntry(
            LocalizedText.Create(l => RulesText.Name(s)[l] + (stats.Expertise.Contains(s) ? " ◆" : stats.IsProficient(s) ? " ●" : "")),
            Text(RulesText.Signed(stats.SkillModifier(s))),
            LocalizedText.Create(l => RulesText.Name(Skills.AbilityOf(s))[l]
                + (stats.Expertise.Contains(s) ? l.Pick(", expertise", ", expertise") : stats.IsProficient(s) ? l.Pick(", maîtrise", ", proficient") : "")))).ToList();

        var equipment = Sheet.Inventory.Select(e => new SheetEntry(
                catalog.Items.TryGetValue(e.ItemId, out var item) ? item.Name : Text(e.ItemId),
                Text(e.Quantity > 1 ? $"×{e.Quantity}" : ""),
                e.Equipped ? T("équipé", "equipped") : null))
            .Concat(Sheet.StoryItems.Select(i => new SheetEntry(Text(i.Name), Text(i.Quantity > 1 ? $"×{i.Quantity}" : ""))))
            .Append(new SheetEntry(T("Bourse", "Purse"), LocalizedText.Create(l => Sheet.Purse.Format(l))))
            .ToList();

        var sections = new List<SheetSection>();
        var conditions = Sheet.ActiveConditions.Select(c => new SheetEntry(RulesText.Name(c), LocalizedText.Empty)).ToList();
        if (Sheet.ExhaustionLevel > 0)
            conditions.Add(new SheetEntry(RulesText.Exhaustion, Text(Sheet.ExhaustionLevel.ToString())));
        if (conditions.Count > 0)
            sections.Add(new(T("États", "Conditions"), conditions));
        sections.Add(new(T("Caractéristiques", "Abilities"), abilities));
        sections.Add(new(T("Compétences (● maîtrise, ◆ expertise)", "Skills (● proficient, ◆ expertise)"), skills));
        if (stats.Spells.Count > 0)
            sections.Add(new(T("Sorts", "Spells"), stats.Spells
                .OrderBy(s => s.Spell.Level).ThenBy(s => s.Spell.Name.French)
                .Select(s => new SheetEntry(s.Spell.Name,
                    LocalizedText.Create(l => (s.Spell.IsCantrip ? l.Pick("mineur", "cantrip") : l.Pick($"niveau {s.Spell.Level}", $"level {s.Spell.Level}"))
                        + (s.FreeCastId is not null ? l.Pick(", 1 gratuit", ", 1 free") : "")),
                    LocalizedText.Create(l => SpellText.Summary(s.Spell)[l] + l.Pick($" ({s.Source[l]}, {RulesText.Name(s.Ability)[l]})", $" ({s.Source[l]}, {RulesText.Name(s.Ability)[l]})"))))
                .Concat(stats.Spellbook.Where(b => stats.Spells.All(s => s.Spell != b))
                    .Select(b => new SheetEntry(b.Name, T("grimoire, non préparé", "spellbook, not prepared"), SpellText.Summary(b))))
                .ToList()));
        sections.Add(new(T("Équipement", "Equipment"), equipment));
        sections.Add(new(T("Traits et aptitudes", "Traits and features"),
            stats.Features.DistinctBy(f => f.Name.English).Select(f => new SheetEntry(f.Name, f.Source, f.Description)).ToList()));
        sections.Add(new(T("Langues", "Languages"), stats.Languages.Order()
            .Select(id => new SheetEntry(catalog.Languages.TryGetValue(id, out var language) ? language.Name : Text(id), LocalizedText.Empty)).ToList()));

        return new CharacterView(subtitle, gauges, statTiles, sections);
    }

    private string ItemLabel(InventoryEntry entry, Language l)
    {
        var name = catalog.Items.TryGetValue(entry.ItemId, out var item) ? item.Name[l] : entry.ItemId;
        return Quantity(name, entry.Quantity) + (entry.Equipped ? l.Pick(" (équipé)", " (equipped)") : "");
    }

    private static string Quantity(string name, int quantity) => quantity > 1 ? $"{name} ×{quantity}" : name;

    public LocalizedText? Validate(GmAction action)
    {
        switch (action.Type)
        {
            case RequestCheck:
                if (!TryParseTest(action.GetString("test"), out _, out _))
                    return Invalid("test", action.GetString("test"));
                return IsAttack(action) ?? ValidateRoll(action);

            case RequestSave:
                if (!RulesText.TryParseAbility(action.GetString("ability"), out _))
                    return Invalid("ability", action.GetString("ability"));
                if (!TryParseAgainst(action.GetString("against"), out _))
                    return Invalid("against", action.GetString("against"));
                return IsAttack(action) ?? ValidateRoll(action);

            case GiveItem:
                if (action.GetText("item") is null)
                    return Missing("item");
                return action.GetInt("quantity") is >= 1 ? null : Invalid("quantity", action.GetInt("quantity")?.ToString());

            case TakeItem:
            {
                if (action.GetText("item") is not { } name)
                    return Missing("item");
                if (action.GetInt("quantity") is not (>= 1 and var quantity))
                    return Invalid("quantity", action.GetInt("quantity")?.ToString());
                int owned = OwnedQuantity(name);
                if (owned == 0)
                    return LocalizedText.Create(l => l.Pick(
                        $"{Sheet.Name} ne possède pas « {name} ». Objets possédés : {OwnedItems(l)}.",
                        $"{Sheet.Name} does not own \"{name}\". Owned items: {OwnedItems(l)}."));
                return owned < quantity
                    ? new($"{Sheet.Name} n'a que {owned} « {name} ».", $"{Sheet.Name} only has {owned} \"{name}\".")
                    : null;
            }

            case GiveMoney or TakeMoney:
            {
                if (ParseMoney(action) is not { } amount)
                    return Invalid("amount/currency", $"{action.GetInt("amount")} {action.GetString("currency")}");
                if (action.Type == TakeMoney && amount > Sheet.Purse)
                    return LocalizedText.Create(l => l.Pick(
                        $"{Sheet.Name} n'a que {Sheet.Purse.Format(l)}.",
                        $"{Sheet.Name} only has {Sheet.Purse.Format(l)}."));
                return null;
            }

            case AwardXp:
                if (action.GetInt("amount") is not >= 1)
                    return Invalid("amount", action.GetInt("amount")?.ToString());
                return null;

            case StartCombat:
            {
                if (action.GetText("monster") is not { } name || Encounters.FindMonster(catalog, name) is null)
                    return LocalizedText.Create(l => l.Pick(
                        $"Adversaire inconnu « {action.GetText("monster")} ». Adversaires possibles : {string.Join(", ", catalog.Monsters.Values.Select(m => m.Name[l]))}.",
                        $"Unknown enemy \"{action.GetText("monster")}\". Possible enemies: {string.Join(", ", catalog.Monsters.Values.Select(m => m.Name[l]))}."));
                if (action.GetInt("count") is not (>= 1 and <= 10))
                    return Invalid("count", action.GetInt("count")?.ToString());
                if (ParseDistance(action.GetString("distance")) is null)
                    return Invalid("distance", action.GetString("distance"));
                return Sheet.CurrentHitPoints > 0
                    ? null
                    : new($"{Sheet.Name} est à 0 point de vie et ne peut pas combattre.", $"{Sheet.Name} is at 0 Hit Points and cannot fight.");
            }

            case Rest:
                return ParseRest(action.GetString("kind")) is { } kind
                    ? Rests.CannotRest(Sheet, kind)
                    : Invalid("kind", action.GetString("kind"));

            default:
                throw new ArgumentException($"Not an SRD 5.2.1 action: {action.Type}.", nameof(action));
        }
    }

    public GmActionResult Apply(GmAction action)
    {
        if (Validate(action) is { } error)
            return new GmActionRejected(error);

        switch (action.Type)
        {
            case RequestCheck or RequestSave:
            {
                var (spec, label) = BuildSpec(action);
                var mode = spec.Situational == RollMode.Normal ? null : spec.Situational.Name();
                return new GmRollRequired(LocalizedText.Create(l =>
                    $"{label[l]}{l.Pick($", DD {spec.Dc}", $", DC {spec.Dc}")}"
                    + (mode is null ? "" : $" ({mode[l]})")
                    + (action.GetText("reason") is { } reason ? $" — {reason}" : "")));
            }

            case GiveItem:
            {
                var name = action.GetText("item")!;
                var quantity = action.GetInt("quantity")!.Value;
                if (FindCatalogItem(name) is { } item)
                {
                    Sheet = Sheet with { Inventory = Add(Sheet.Inventory, item.Id, quantity) };
                    return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet obtenu : ", "Item gained: ") + Quantity(item.Name[l], quantity)));
                }
                var stored = Sheet.StoryItems.FirstOrDefault(i => SameName(i.Name, name));
                var storyItems = Sheet.StoryItems.Where(i => i != stored).Append(new StoryItem(stored?.Name ?? name, (stored?.Quantity ?? 0) + quantity)).ToList();
                Sheet = Sheet with { StoryItems = storyItems };
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet obtenu : ", "Item gained: ") + Quantity(name, quantity)));
            }

            case TakeItem:
            {
                var name = action.GetText("item")!;
                var quantity = action.GetInt("quantity")!.Value;
                var removed = Remove(name, quantity);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet perdu : ", "Item lost: ") + Quantity(removed[l], quantity)));
            }

            case GiveMoney or TakeMoney:
            {
                var amount = ParseMoney(action)!.Value;
                bool gain = action.Type == GiveMoney;
                Sheet = Sheet with { Purse = gain ? Sheet.Purse + amount : Sheet.Purse - amount };
                return new GmActionApplied(LocalizedText.Create(l => (gain ? "+" : "−") + amount.Format(l)
                    + l.Pick($" (bourse : {Sheet.Purse.Format(l)})", $" (purse: {Sheet.Purse.Format(l)})")));
            }

            case AwardXp:
            {
                var amount = action.GetInt("amount")!.Value;
                Sheet = Sheet with { Experience = Sheet.Experience + amount };
                int reached = ExperienceThresholds.Count(t => Sheet.Experience >= t);
                var levelUp = reached > Sheet.Level
                    ? new LocalizedText(
                        $" Niveau {reached} atteint (la montée de niveau sera gérée dans une prochaine version).",
                        $" Level {reached} reached (leveling up will come in a later version).")
                    : null;
                var reason = action.GetText("reason");
                return new GmActionApplied(LocalizedText.Create(l =>
                    $"+{amount} {l.Pick("PX", "XP")}" + (reason is null ? "" : $" ({reason})")
                    + l.Pick($", total {Sheet.Experience} PX.", $", total {Sheet.Experience} XP.") + (levelUp?[l] ?? "")));
            }

            case StartCombat:
            {
                var group = EnemyGroup(action);
                var monster = catalog.Monsters[group.MonsterId];
                return new GmEncounterRequired(LocalizedText.Create(l => l.Pick("Combat : ", "Fight: ")
                    + (group.Count > 1 ? $"{group.Count} × " : "") + monster.Name[l] + $" ({group.Range.Name()[l]})"));
            }

            case Rest:
            {
                var stats = Stats();
                if (ParseRest(action.GetString("kind")) == RestKind.Long)
                {
                    var result = Rests.LongRest(stats);
                    Sheet = result.Sheet;
                    return new GmActionApplied(RestText(RestKind.Long, result));
                }
                // Hit Point Dice to roll: the player confirms, like any roll.
                if (stats.RemainingHitDice > 0 && Sheet.CurrentHitPoints < stats.MaxHitPoints)
                    return new GmRollRequired(LocalizedText.Create(l => RestKind.Short.Name()[l] + l.Pick(
                        $" : dés de vie (d{stats.HitDie}, {stats.RemainingHitDice} restant(s), PV {Sheet.CurrentHitPoints}/{stats.MaxHitPoints})",
                        $": Hit Point Dice (d{stats.HitDie}, {stats.RemainingHitDice} left, HP {Sheet.CurrentHitPoints}/{stats.MaxHitPoints})")));
                var shortRest = Rests.ShortRest(stats, NoDice.Instance);
                Sheet = shortRest.Sheet;
                return new GmActionApplied(RestText(RestKind.Short, shortRest));
            }

            default:
                throw new ArgumentException($"Not an SRD 5.2.1 action: {action.Type}.", nameof(action));
        }
    }

    private static LocalizedText RestText(RestKind kind, RestResult result) =>
        LocalizedText.Create(l => kind.Name()[l] + l.Pick(" terminé.\n", " finished.\n") + result.Text[l]);

    /// <summary>For a Short Rest spending no Hit Point Die.</summary>
    private sealed class NoDice : IRandomSource
    {
        public static readonly NoDice Instance = new();
        public int NextInt(int minInclusive, int maxInclusive) => throw new InvalidOperationException("No roll expected.");
    }

    public GmRollResolution Roll(GmAction action, IRandomSource random)
    {
        if (action.Type is not (RequestCheck or RequestSave or Rest) || Validate(action) is not null)
            throw new ArgumentException($"Not a valid roll request: {action.Arguments.GetRawText()}.", nameof(action));

        if (action.Type == Rest)
        {
            var rest = Rests.ShortRest(Stats(), random);
            Sheet = rest.Sheet;
            var text = RestText(RestKind.Short, rest);
            return new GmRollResolution(text, text, null);
        }

        var (spec, label) = BuildSpec(action);
        var result = D20TestResolver.Resolve(Stats().BuildTest(spec), random);
        var reason = action.GetText("reason");
        var detail = D20TestText.Describe(result, label);
        var report = LocalizedText.Create(l =>
            label[l] + l.Pick($" DD {spec.Dc}", $" DC {spec.Dc}") + (reason is null ? "" : $" ({reason})")
            + l.Pick($" : total {result.Total}", $": total {result.Total}") + D20TestText.Outcome(result)[l].ToUpper(l.Culture()));
        return new GmRollResolution(detail, report, result.Success);
    }

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random)
    {
        if (actions.Count == 0 || actions.Any(a => a.Type != StartCombat || Validate(a) is not null))
            throw new ArgumentException("Encounters start from valid start_combat actions.", nameof(actions));
        return new Srd521Encounter(this, Fight.Start(catalog, Sheet, actions.Select(EnemyGroup).ToList(), random));
    }

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        new Srd521Encounter(this, Fight.Restore(catalog, Srd521Encounter.Load(state), random));

    private EnemyGroup EnemyGroup(GmAction action) => new(
        Encounters.FindMonster(catalog, action.GetText("monster")!)!.Id,
        action.GetInt("count")!.Value,
        ParseDistance(action.GetString("distance"))!.Value);

    private static CombatRange? ParseDistance(string? text) =>
        text is null ? null
        : Distances.Where(d => SameName(text, d.Label.French) || SameName(text, d.Label.English)).Select(d => (CombatRange?)d.Range).FirstOrDefault()
          ?? (CombatRanges.TryParse(text, out var range) ? range : null);

    private (D20TestSpec Spec, LocalizedText Label) BuildSpec(GmAction action)
    {
        var dc = action.GetInt("dc")!.Value;
        var mode = ParseMode(action.GetString("mode"))!.Value;
        if (action.Type == RequestCheck)
        {
            TryParseTest(action.GetString("test"), out var skill, out var ability);
            if (skill is { } s)
            {
                var a = Skills.AbilityOf(s);
                return (D20TestSpec.Check(s, dc) with { Situational = mode }, LocalizedText.Create(l => l.Pick(
                    $"Test de {RulesText.Name(a)[l]} ({RulesText.Name(s)[l]})",
                    $"{RulesText.Name(a)[l]} ({RulesText.Name(s)[l]}) check")));
            }
            return (D20TestSpec.Check(ability, dc) with { Situational = mode }, LocalizedText.Create(l => l.Pick(
                $"Test de {RulesText.Name(ability)[l]}",
                $"{RulesText.Name(ability)[l]} check")));
        }

        RulesText.TryParseAbility(action.GetString("ability"), out var saveAbility);
        TryParseAgainst(action.GetString("against"), out var against);
        return (D20TestSpec.Save(saveAbility, dc) with { Situational = mode, Against = against }, LocalizedText.Create(l => l.Pick(
            $"Jet de sauvegarde de {RulesText.Name(saveAbility)[l]}",
            $"{RulesText.Name(saveAbility)[l]} saving throw")));
    }

    /// <summary>Word starts (normalized) betraying an attack resolved as a check, which small models tend to do.</summary>
    private static readonly string[] AttackWords = ["attaqu", "attack", "frapp", "poignard", "assomm", "tirersur", "strike", "stab", "shootat", "combat", "fight"];

    /// <summary>Rejects checks and saves whose reason is an attack: fights are played by the engine (start_combat).</summary>
    private static LocalizedText? IsAttack(GmAction action)
    {
        var reason = RulesText.Normalize(action.GetString("reason") ?? "");
        return AttackWords.Any(reason.Contains)
            ? new("Une attaque ne se résout pas par un test ni une sauvegarde : lance le combat avec start_combat (le moteur joue les attaques).",
                "An attack is not resolved by a check or a save: start the fight with start_combat (the engine plays the attacks).")
            : null;
    }

    private static LocalizedText? ValidateRoll(GmAction action)
    {
        if (action.GetInt("dc") is not (>= 1 and <= 40))
            return Invalid("dc", action.GetInt("dc")?.ToString());
        return ParseMode(action.GetString("mode")) is null ? Invalid("mode", action.GetString("mode")) : null;
    }

    private static bool TryParseTest(string? text, out Skill? skill, out Ability ability)
    {
        skill = null;
        ability = default;
        if (RulesText.TryParseSkill(text, out var parsedSkill))
        {
            skill = parsedSkill;
            ability = Skills.AbilityOf(parsedSkill);
            return true;
        }
        foreach (var candidate in AbilityScores.All)
        {
            var label = AbilityAloneLabel(candidate);
            if (text is not null && (SameName(text, label.French) || SameName(text, label.English)))
            {
                ability = candidate;
                return true;
            }
        }
        return RulesText.TryParseAbility(text, out ability);
    }

    private static bool TryParseAgainst(string? text, out Condition? condition)
    {
        condition = null;
        if (text is not null && (SameName(text, NoCondition.French) || SameName(text, NoCondition.English)))
            return true;
        if (!RulesText.TryParseCondition(text, out var parsed))
            return false;
        condition = parsed;
        return true;
    }

    private static RestKind? ParseRest(string? text) =>
        text is null ? null : RestKinds.Where(k => SameName(text, k.Label.French) || SameName(text, k.Label.English)).Select(k => (RestKind?)k.Kind).FirstOrDefault();

    private static RollMode? ParseMode(string? text) =>
        text is null ? null : Modes.Where(m => SameName(text, m.Label.French) || SameName(text, m.Label.English)).Select(m => (RollMode?)m.Mode).FirstOrDefault();

    private static Money? ParseMoney(GmAction action)
    {
        if (action.GetInt("amount") is not (>= 1 and var amount) || action.GetString("currency") is not { } currency)
            return null;
        return Currencies.Where(c => SameName(currency, c.Unit) || SameName(currency, c.Label.French) || SameName(currency, c.Label.English))
            .Select(c => (Money?)c.Create(amount))
            .FirstOrDefault();
    }

    /// <summary>Catalog item by id or by name in either language (case, accents and spacing ignored).</summary>
    private ItemDefinition? FindCatalogItem(string name) =>
        catalog.Items.Values.FirstOrDefault(i => i.Id == name || SameName(i.Id, name) || SameName(i.Name.French, name) || SameName(i.Name.English, name));

    private int OwnedQuantity(string name)
    {
        if (FindCatalogItem(name) is { } item)
            return Sheet.Inventory.Where(e => e.ItemId == item.Id).Sum(e => e.Quantity);
        return Sheet.StoryItems.Where(i => SameName(i.Name, name)).Sum(i => i.Quantity);
    }

    private string OwnedItems(Language l)
    {
        var items = Sheet.Inventory.Select(e => ItemLabel(e, l)).Concat(Sheet.StoryItems.Select(i => Quantity(i.Name, i.Quantity))).ToList();
        return items.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", items);
    }

    /// <summary>Removes items (unequipped stacks first) and returns the item's name.</summary>
    private LocalizedText Remove(string name, int quantity)
    {
        if (FindCatalogItem(name) is { } item)
        {
            var inventory = Sheet.Inventory.ToList();
            int left = quantity;
            foreach (var entry in inventory.Where(e => e.ItemId == item.Id).OrderBy(e => e.Equipped).ToList())
            {
                int taken = Math.Min(left, entry.Quantity);
                int index = inventory.IndexOf(entry);
                if (taken == entry.Quantity)
                    inventory.RemoveAt(index);
                else
                    inventory[index] = entry with { Quantity = entry.Quantity - taken };
                left -= taken;
                if (left == 0)
                    break;
            }
            Sheet = Sheet with { Inventory = inventory };
            return item.Name;
        }

        var stored = Sheet.StoryItems.First(i => SameName(i.Name, name));
        var storyItems = Sheet.StoryItems.Where(i => i != stored).ToList();
        if (stored.Quantity > quantity)
            storyItems.Add(stored with { Quantity = stored.Quantity - quantity });
        Sheet = Sheet with { StoryItems = storyItems };
        return LocalizedText.Invariant(stored.Name);
    }

    private static IReadOnlyList<InventoryEntry> Add(IReadOnlyList<InventoryEntry> inventory, string itemId, int quantity)
    {
        var list = inventory.ToList();
        int index = list.FindIndex(e => e.ItemId == itemId && !e.Equipped);
        if (index >= 0)
            list[index] = list[index] with { Quantity = list[index].Quantity + quantity };
        else
            list.Add(new InventoryEntry(itemId, quantity));
        return list;
    }

    private static bool SameName(string a, string b) => RulesText.Normalize(a) == RulesText.Normalize(b);

    private static LocalizedText Missing(string parameter) =>
        new($"Paramètre « {parameter} » manquant ou vide.", $"Parameter \"{parameter}\" is missing or empty.");

    private static LocalizedText Invalid(string parameter, string? value) =>
        new($"Valeur invalide pour « {parameter} » : « {value} ».", $"Invalid value for \"{parameter}\": \"{value}\".");
}
