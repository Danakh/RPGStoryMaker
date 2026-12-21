using System.Text;
using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>An SRD 5.2.1 character in a game: resolves the GM's system actions against its <see cref="CharacterSheet"/>.</summary>
public sealed partial class Srd521PlayerCharacter(CharacterSheet sheet, RulesCatalog catalog) : IPlayerCharacter
{
    public CharacterSheet Sheet
    {
        get => _sheet;
        // A character who dies from now on has their death on the game clock (Magic.Resurrection); a sheet loaded dead has none.
        internal set => _sheet = value.Dead && !_sheet.Dead && value.MinutesDead is null && value.BecameMonster is null ? value with { MinutesDead = 0 } : value;
    }

    private CharacterSheet _sheet = AdoptCatalogItems(Equipment.Upgrade(sheet, catalog), catalog);

    /// <summary>
    /// Story items that are catalog items under another name (a "Potion de soins" given before potions were in the catalog)
    /// become catalog items, with their rules.
    /// </summary>
    private static CharacterSheet AdoptCatalogItems(CharacterSheet sheet, RulesCatalog catalog)
    {
        var adopted = sheet.StoryItems.Select(i => (Story: i, Item: Consumables.FindInCatalog(catalog, i.Name))).Where(p => p.Item is not null && !p.Story.Equipped).ToList();
        if (adopted.Count == 0)
            return sheet;
        foreach (var (story, item) in adopted)
            sheet = sheet with { Inventory = Add(sheet.Inventory, item!.Id, story.Quantity) };
        return sheet with { StoryItems = sheet.StoryItems.Except(adopted.Select(p => p.Story)).ToList() };
    }

    public string Name => Sheet.Name;

    internal RulesCatalog Catalog => catalog;

    public ICharacterChoices? PendingChoices =>
        Sheet.Dead ? null
        : Sheet.HeldRoll is { Reroll: null } ? new Srd521InspirationChoice(this)
        : CharacterEvaluator.Evaluate(Sheet, catalog).PendingChoices.Count > 0 ? new Srd521PendingChoices(this)
        : Sheet.LevelUpReplacementReady && Stats().LevelUpReplacement is not null && Srd521LevelUpReplacement.HasAnything(this) ? new Srd521LevelUpReplacement(this)
        : Sheet.MemorizeSpellReady && Stats().MemorizeSpellSource is not null ? new Srd521MemorizeSpell(this)
        : null;

    public bool IsDead => Sheet.Dead;

    public int? Level => Sheet.Level;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Sheet, CharacterSheetJson.Options);

    /// <summary>Called by an encounter while it goes on (<paramref name="fight"/>) and when it ends (null).</summary>
    internal void Update(CharacterSheet sheet, Fight? fight = null)
    {
        Sheet = sheet;
        _fight = fight;
    }

    /// <summary>The fight going on: the sheet offers fight commands (draw, put away) instead of equipping items.</summary>
    private Fight? _fight;

    private bool InFight => _fight is not null;

    public LocalizedText Command(string command) => Command(command, null);

    public LocalizedText Command(string command, IRandomSource? random)
    {
        var words = command.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var item = words.ElementAtOrDefault(1) ?? "";
        if (ResurrectCommand(words, random) is { } resurrected)
            return resurrected;
        (CharacterSheet Sheet, LocalizedText Note) result = (words.Length == 0 ? "" : RulesText.Normalize(words[0])) switch
        {
            "equiper" or "equipe" or "equip" or "porter" or "wear" or "degainer" or "draw" when item.Length > 0 =>
                Equipment.Equip(Sheet, catalog, item),
            "desequiper" or "desequipe" or "unequip" or "ranger" or "retirer" or "remove" or "stow" when item.Length > 0 =>
                Equipment.Unequip(Sheet, catalog, item),
            "poser" or "lacher" or "drop" when item.Length > 0 => Equipment.Drop(Sheet, catalog, item),
            "ramasser" or "pickup" when item.Length > 0 => Equipment.PickUp(Sheet, catalog, item, inHand: true),
            "eteindre" or "putout" when item.Length > 0 => PutOut(item),
            "capote" or "hood" => LightSources.Hood(Sheet, catalog, item),
            "remplir" or "refill" or "fill" => LightSources.RefillNow(Sheet, catalog, item),
            "aptitude" or "ability" when item.Length > 0 => AbilityFromSheet(item, random),
            "reprendre" or "revert" when Sheet.WildShapeForm is not null => (Sheet with { WildShapeForm = null }, new LocalizedText($"{Sheet.Name} reprend sa forme.", $"{Sheet.Name} reverts to their form.")),
            "inspiration" => Inspiration.Prefer(Sheet, item.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            "pacte" or "pact" or "lier" or "bond" when item.Length > 0 => PactWeapon.Bond(Stats(), catalog, item, inHand: true),
            "utiliser" or "utilise" or "use" or "boire" or "bois" or "drink" or "manger" or "mange" or "eat" or "enduire" or "coat" when item.Length > 0 =>
                UseFromSheet(item, random),
            _ => throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Commande inconnue : « {command} » (équiper <objet>, déséquiper <objet>, poser <objet>, ramasser <objet>, éteindre <objet>, capote <lanterne>, remplir <lampe>, utiliser <objet>).",
                $"Unknown command: \"{command}\" (equip <item>, unequip <item>, drop <item>, pickup <item>, putout <item>, hood <lantern>, refill <lamp>, use <item>)."))),
        };
        Sheet = result.Sheet;
        var note = TendLights(result.Note);
        Perceive(_surroundings); // what was set down lies here
        return note;
    }

    /// <summary>
    /// XP of the fight just won, already added by the engine: until the next applied action, an award_xp of that amount
    /// is the GM granting it twice (small models do, despite the report). It is refused once.
    /// </summary>
    private int? _fightExperience;

    internal void FightWon(int experience) => _fightExperience = experience;

    /// <summary>
    /// XP amounts of the foes of a fight just lost or fled (each foe still standing, and their total): until the next applied
    /// action, an award_xp of one of them is the GM rewarding creatures "avoided" or overcome by a fight the character lost.
    /// It is refused once.
    /// </summary>
    private HashSet<int>? _lostFightExperience;

    public void FightLost(IReadOnlyList<int> standing) =>
        _lostFightExperience = standing.Count == 0 ? null : [.. standing, standing.Sum()];

    internal CharacterStats Stats()
    {
        var evaluation = CharacterEvaluator.Evaluate(Sheet, catalog);
        if (evaluation.Stats is null || evaluation.Errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Fiche de {Sheet.Name} invalide : {string.Join(" ", evaluation.Errors.Select(e => e[l]))}",
                $"Invalid character sheet for {Sheet.Name}: {string.Join(" ", evaluation.Errors.Select(e => e[l]))}")));
        return evaluation.Stats;
    }

    /// <summary>The Beast whose form the character has taken (Wild Shape), or null.</summary>
    internal MonsterDefinition? WildShapeBeast => Sheet.WildShapeForm is { } id ? catalog.Monsters.GetValueOrDefault(id) : null;

    /// <summary>A save or check of the character, in their Wild Shape form if they have taken one.</summary>
    internal D20TestSetup BuildTest(D20TestSpec spec) => Stats().BuildTest(spec, WildShapeBeast);

    public LocalizedText Describe()
    {
        var stats = Stats();
        return LocalizedText.Create(l =>
        {
            var sb = new StringBuilder();
            sb.AppendLine(l.Pick(
                $"{Sheet.Name} — {stats.Species.Name[l]}, {stats.ClassLabel[l]} niveau {Sheet.Level}, historique {stats.Background.Name[l]}. PX : {Sheet.Experience}.",
                $"{Sheet.Name} — {stats.Species.Name[l]}, level {Sheet.Level} {stats.ClassLabel[l]}, {stats.Background.Name[l]} background. XP: {Sheet.Experience}."));
            if (PronounsText.Label(Sheet.Pronouns) is { } pronouns)
                sb.AppendLine(l.Pick("Pronoms : ", "Pronouns: ") + pronouns[l] + ".");
            if (Sheet.Dead)
                sb.AppendLine(l.Pick("MORT", "DEAD") + (ReferenceEquals(Group.Hero, this) ? l.Pick(" — ramener : ", " — can come back: ") + Group.BringBackText(this)[l] : "") + ".");
            sb.AppendLine(l.Pick("PV ", "HP ") + $"{Sheet.CurrentHitPoints}/{stats.MaxHitPoints}"
                + l.Pick(", CA ", ", AC ") + stats.ArmorClass.Total
                + l.Pick(", Vitesse ", ", Speed ") + RulesText.Distance(stats.Speed, l)
                + l.Pick(", Bonus de maîtrise ", ", Proficiency Bonus ") + RulesText.Signed(stats.ProficiencyBonus)
                + l.Pick(", Perception passive ", ", Passive Perception ") + stats.PassivePerception
                + (stats.Darkvision > 0 ? l.Pick(", Vision dans le noir ", ", Darkvision ") + RulesText.Distance(stats.Darkvision, l) : "")
                + (stats.SwimSpeed > 0 ? l.Pick(", Vitesse de nage ", ", Swim Speed ") + RulesText.Distance(stats.SwimSpeed, l) : "")
                + (stats.ClimbSpeed > 0 ? l.Pick(", Vitesse d’escalade ", ", Climb Speed ") + RulesText.Distance(stats.ClimbSpeed, l) : "")
                + (stats.FlySpeed > 0 ? l.Pick(", Vitesse de vol ", ", Fly Speed ") + RulesText.Distance(stats.FlySpeed, l) : "")
                + (stats.BreathAnywhereSource is not null ? l.Pick(", respire dans tout environnement", ", breathes in any environment")
                    : stats.WaterBreathingSource is not null ? l.Pick(", respire sous l’eau", ", breathes underwater") : "") + ".");
            sb.AppendLine(l.Pick("Caractéristiques : ", "Abilities: ") + string.Join(", ", AbilityScores.All.Select(a =>
                $"{RulesText.Abbreviation(a)[l]} {stats.Abilities[a]} ({RulesText.Signed(stats.AbilityModifier(a))})")));
            sb.AppendLine(l.Pick("Jets de sauvegarde maîtrisés : ", "Proficient saving throws: ") + string.Join(", ", stats.SavingThrowProficiencies.Order().Select(a =>
                $"{RulesText.Name(a)[l]} {RulesText.Signed(stats.SavingThrowModifier(a))}")));
            sb.AppendLine(l.Pick("Compétences maîtrisées : ", "Proficient skills: ") + string.Join(", ", stats.SkillProficiencies.Order().Select(s =>
                $"{RulesText.Name(s)[l]} {RulesText.Signed(stats.SkillModifier(s))}")));
            sb.AppendLine(l.Pick("Langues : ", "Languages: ") + string.Join(", ", stats.Languages.Order().Select(id =>
                catalog.Languages.TryGetValue(id, out var language) ? language.Name[l] : id)));
            if (stats.ToolProficiencies.Count > 0)
                sb.AppendLine(l.Pick("Outils maîtrisés : ", "Tool proficiencies: ") + string.Join(", ", stats.ToolProficiencies.Order(StringComparer.Ordinal).Select(id =>
                    catalog.Items.TryGetValue(id, out var tool) ? tool.Name[l] : id)));
            if (Sheet.HeroicInspiration)
                sb.AppendLine(Sheet.KeepInspiration
                    ? l.Pick("Inspiration héroïque : oui (le joueur la garde pour plus tard : pas de relance automatique).", "Heroic Inspiration: yes (the player keeps it for later: no automatic reroll).")
                    : Sheet.AskInspiration
                    ? l.Pick("Inspiration héroïque : oui (hors combat, le joueur choisit de relancer ou non un jet raté).", "Heroic Inspiration: yes (out of fights, the player chooses whether to reroll a failed roll).")
                    : l.Pick("Inspiration héroïque : oui (relance automatique du prochain test ou jet de sauvegarde raté).",
                        "Heroic Inspiration: yes (automatic reroll of the next failed check or saving throw)."));

            var conditions = Sheet.ActiveConditions.Select(c => RulesText.Name(c)[l]).ToList();
            if (Sheet.ExhaustionLevel > 0)
                conditions.Add($"{RulesText.Exhaustion[l]} {Sheet.ExhaustionLevel}");
            conditions.AddRange(Curses.Of(Sheet).Select(c => Curses.Name(c)[l] + (c == Curses.MummyRot
                ? l.Pick($" (ne récupère aucun PV, maximum −{Curses.MummyRotDecrease} toutes les 24 heures ; levée par Délivrance des malédictions ou end_condition)",
                    $" (regains no HP, maximum −{Curses.MummyRotDecrease} every 24 hours; lifted by Remove Curse or end_condition)")
                : Curses.Lycanthrope(c) is { } lycanthrope
                ? l.Pick($" (à 0 point de vie, devient {lycanthrope.Name[l]} sous le contrôle du MJ ; levée par Délivrance des malédictions ou end_condition)",
                    $" (at 0 Hit Points, becomes a {lycanthrope.Name[l]} under the GM’s control; lifted by Remove Curse or end_condition)") : "")));
            sb.AppendLine(l.Pick("États : ", "Conditions: ") + (conditions.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", conditions)));
            if (ItemEffectsText(l) is { } itemEffects)
                sb.AppendLine(itemEffects);
            if (TimedEffectsText(l) is { } timed)
                sb.AppendLine(timed);
            if (PoisonsText(l) is { } poisons)
                sb.AppendLine(poisons);
            if (Sheet.DehydrationExhaustion > 0)
                sb.AppendLine(l.Pick($"Déshydratation : {Sheet.DehydrationExhaustion} niveau(x) d’Épuisement qu’aucun repos n’ôte tant qu’il n’a pas bu son quota d’eau pour une journée (end_condition « {DehydrationLabel.French} »).",
                    $"Dehydration: {Sheet.DehydrationExhaustion} Exhaustion level(s) no rest removes until they drink a full day’s water (end_condition \"{DehydrationLabel.English}\")."));

            var worn = Sheet.Inventory.Where(e => e.Equipped).Select(e => ItemLabel(e, l))
                .Concat(Sheet.StoryItems.Where(i => i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
            var carried = Sheet.Inventory.Where(e => !e.Equipped).Select(e => ItemLabel(e, l))
                .Concat(Sheet.StoryItems.Where(i => !i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
            sb.AppendLine(l.Pick("Équipé : ", "Equipped: ") + (worn.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", worn)));
            sb.AppendLine(l.Pick("Sac (non équipé, sans effet) : ", "Pack (not equipped, no effect): ") + (carried.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", carried)));
            if (GroundLine(l) is { } ground)
                sb.AppendLine(ground);
            if (SightLine(stats, l) is { } sight)
                sb.AppendLine(sight);
            sb.AppendLine(l.Pick("Bourse : ", "Purse: ") + Sheet.Purse.Format(l));
            if (stats.Spells.Count > 0)
                sb.AppendLine(SpellsLine(stats, l));
            sb.AppendLine(l.Pick("Dés de vie : ", "Hit Point Dice: ") + $"{stats.RemainingHitDice}/{stats.MaxHitDice} (d{stats.HitDie})"
                + string.Concat(stats.LimitedUses.Select(f => $", {f.Name[l]} {stats.RemainingUses(f)}/{f.Maximum}")) + ".");
            if (!InFight && FieldAbilitiesLine(stats, l) is { } usable)
                sb.AppendLine(usable);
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
            $"{stats.Species.Name[l]}, {stats.ClassLabel[l]} niveau {Sheet.Level} — historique {stats.Background.Name[l]} — {Sheet.Experience} PX",
            $"{stats.Species.Name[l]}, level {Sheet.Level} {stats.ClassLabel[l]} — {stats.Background.Name[l]} background — {Sheet.Experience} XP"));

        var gauges = new List<Gauge> { new(T("Points de vie", "Hit Points"), Sheet.CurrentHitPoints, stats.MaxHitPoints) };
        if (Sheet.TemporaryHitPoints > 0)
            gauges.Add(new(T("Points de vie temporaires", "Temporary Hit Points"), Sheet.TemporaryHitPoints, Sheet.TemporaryHitPoints));
        gauges.Add(new(LocalizedText.Create(l => l.Pick($"Dés de vie (d{stats.HitDie})", $"Hit Point Dice (d{stats.HitDie})")), stats.RemainingHitDice, stats.MaxHitDice));
        gauges.AddRange(stats.LimitedUses.Select(f => new Gauge(f.Name, stats.RemainingUses(f), f.Maximum)));
        var abilityCommands = stats.LimitedUses.SelectMany(f => AbilityCommands(stats, f)).ToList();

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
        if (stats.SwimSpeed > 0)
            statTiles.Add(new(T("Vitesse de nage", "Swim Speed"), LocalizedText.Create(l => RulesText.Distance(stats.SwimSpeed, l))));
        if (stats.ClimbSpeed > 0)
            statTiles.Add(new(T("Vitesse d’escalade", "Climb Speed"), LocalizedText.Create(l => RulesText.Distance(stats.ClimbSpeed, l))));
        if (stats.FlySpeed > 0)
            statTiles.Add(new(T("Vitesse de vol", "Fly Speed"), LocalizedText.Create(l => RulesText.Distance(stats.FlySpeed, l))));
        if (LightTile(stats) is { } light)
            statTiles.Add(light);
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

        var equipment = Sheet.Inventory.OrderByDescending(e => e.Equipped).Select(e =>
            {
                var item = catalog.Items.GetValueOrDefault(e.ItemId);
                var state = ItemState(e.Quantity, e.Equipped, item is WeaponDefinition || Equipment.IsHeldGear(item), Vision.IsLightSource(item));
                if (item is GearDefinition gear && Consumables.UsesLeft(Sheet, gear) is { } left)
                    state = LocalizedText.Create(l => string.Join(" — ", new[] { state[l], l.Pick($"{left}/{gear.Use!.Uses} utilisations", $"{left}/{gear.Use!.Uses} uses") }.Where(s => s.Length > 0)));
                var shown = item?.Name is { } named ? LocalizedText.Create(l => named[l] + PactWeapon.Tag(Sheet, e.ItemId)[l]) : Text(e.ItemId);
                return new SheetEntry(shown, state, item is GearDefinition { Use: not null } consumable ? Consumables.Summary(consumable) : null)
                {
                    Commands = item is null ? [] : ItemCommands(item, e.Equipped),
                };
            })
            .Concat(GroundEntries())
            .Concat(Sheet.StoryItems.OrderByDescending(i => i.Equipped).Select(i => new SheetEntry(Text(i.Name), ItemState(i.Quantity, i.Equipped, weapon: false))
            {
                Commands = InFight ? [] : [EquipCommand(i.Name, i.Equipped, weapon: false)],
            }))
            .Append(new SheetEntry(T("Bourse", "Purse"), LocalizedText.Create(l => Sheet.Purse.Format(l))))
            .ToList();

        var sections = new List<SheetSection>();
        var conditions = Sheet.ActiveConditions.Select(c => new SheetEntry(RulesText.Name(c), LocalizedText.Empty)).ToList();
        if (Sheet.ExhaustionLevel > 0)
            conditions.Add(new SheetEntry(RulesText.Exhaustion, Text(Sheet.ExhaustionLevel.ToString())));
        conditions.AddRange(Curses.Of(Sheet).Select(c => new SheetEntry(Curses.Name(c), LocalizedText.Empty)));
        conditions.AddRange(Sheet.ItemEffects.Select(effect => new SheetEntry(ItemEffectName(effect),
            Sheet.MinutesLeft(TimedEffect.OfItem(effect)) is { } itemLeft ? GameTime.Duration(itemLeft) : LocalizedText.Empty)));
        conditions.AddRange(Sheet.ActiveSpells.Where(id => Sheet.MinutesLeft(TimedEffect.OfSpell(id)) is not null).Select(id => new SheetEntry(
            catalog.Spells.TryGetValue(id, out var spell) ? spell.Name : LocalizedText.Invariant(id), GameTime.Duration(Sheet.MinutesLeft(TimedEffect.OfSpell(id))!.Value),
            T("Temps restant", "Time left"))));
        if (Sheet.HeroicInspiration)
        {
            var keep = new SheetCommand(new("Garder", "Keep"), "inspiration keep", new("Ne pas la dépenser tant que vous ne le décidez pas", "Do not spend it until you decide to"));
            var auto = new SheetCommand(new("Dépenser au prochain échec", "Spend on the next failure"), "inspiration auto", new("Le prochain test ou jet de sauvegarde raté est relancé", "The next failed check or saving throw is rerolled"));
            var ask = new SheetCommand(new("Demander à chaque échec", "Ask at each failure"), "inspiration ask", new("Hors combat, un jet raté attend votre choix : relancer ou non", "Out of fights, a failed roll waits for your choice: reroll or not"));
            conditions.Insert(0, new SheetEntry(T("Inspiration héroïque", "Heroic Inspiration"),
                Sheet.KeepInspiration ? T("gardée", "kept") : Sheet.AskInspiration ? T("au choix", "on request") : T("automatique", "automatic"),
                Sheet.KeepInspiration ? T("Gardée pour plus tard : aucun jet raté n’est relancé", "Kept for later: no failed roll is rerolled")
                    : Sheet.AskInspiration ? T("Hors combat, vous choisissez de relancer ou non un jet raté ; en combat, le prochain jet de sauvegarde raté est relancé",
                        "Out of fights, you choose whether to reroll a failed roll; in fights, the next failed saving throw is rerolled")
                    : T("Relance le prochain test ou jet de sauvegarde raté", "Rerolls the next failed check or saving throw"))
            {
                Commands = Sheet.KeepInspiration ? [auto, ask] : Sheet.AskInspiration ? [keep, auto] : [keep, ask],
            });
        }
        if (FallenSection() is { } fallenSection)
            sections.Insert(0, fallenSection);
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
        if (abilityCommands.Count > 0)
            sections.Add(new(T("Aptitudes à utiliser", "Abilities to use"), FieldAbilities(stats)
                .Select(a => new SheetEntry(a.Name, LocalizedText.Create(l => a.Feature?.Invoke(stats) is { } f ? $"{stats.RemainingUses(f)}/{f.Maximum}" : ""), a.Summary)
                {
                    Commands = [.. abilityCommands.Where(c => c.Command.StartsWith($"ability {a.Id}", StringComparison.Ordinal))],
                })
                .Where(e => e.Commands.Count > 0).ToList()));
        sections.Add(new(T("Équipement", "Equipment"), equipment));
        sections.Add(new(T("Traits et aptitudes", "Traits and features"),
            stats.Features.DistinctBy(f => f.Name.English).Select(f => new SheetEntry(f.Name, f.Source, f.Description)).ToList()));
        sections.Add(new(T("Langues", "Languages"), stats.Languages.Order()
            .Select(id => new SheetEntry(catalog.Languages.TryGetValue(id, out var language) ? language.Name : Text(id), LocalizedText.Empty)).ToList()));

        return new CharacterView(subtitle, gauges, statTiles, sections);
    }

    /// <summary>"×2 — en main", "équipé", "".</summary>
    private static LocalizedText ItemState(int quantity, bool equipped, bool weapon, bool light = false) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (quantity > 1)
            parts.Add($"×{quantity}");
        if (equipped)
            parts.Add(light ? l.Pick("en main, allumée", "in hand, lit") : weapon ? l.Pick("en main", "in hand") : l.Pick("équipé", "equipped"));
        return string.Join(" — ", parts);
    });

    /// <summary>
    /// Buttons of an inventory line: out of fights, equip / unequip weapons, armor and shields; in a fight, on the
    /// character's turn (fight commands): put away a weapon in hand, draw a weapon into a free hand — a manipulation (green),
    /// else the Utilize action (orange) —, take off the shield (Utilize action).
    /// </summary>
    private IReadOnlyList<SheetCommand> ItemCommands(ItemDefinition item, bool equipped)
    {
        if (item is GearDefinition { Use: not null } consumable)
            return ConsumableCommands(consumable);
        if (!Equipment.IsEquippable(item))
            return [];
        if (Vision.IsLightSource(item))
            return LightCommands(item, equipped);
        if (_fight is not { } fight)
            return [EquipCommand(item.Id, equipped, item is WeaponDefinition)];

        if (item is ArmorDefinition { Category: ArmorCategory.Shield } && equipped)
            return fight.CanDoffShield() is null
                ? [new SheetCommand(new("Retirer", "Doff"), $"stow {item.Id}",
                    new("Action : Utilisation, ôter le bouclier (il retourne dans le sac)", "Action: Utilize, take off the shield (it goes back to the pack)"), CommandColor.Orange)]
                : [];
        if (item is not WeaponDefinition || fight.WeaponHandlingCost is not { } cost)
            return [];
        var (spent, color) = cost == HandlingCost.Manipulation
            ? (new LocalizedText("Manipulation", "Manipulation"), CommandColor.Green)
            : (new LocalizedText("Action : Utilisation", "Action: Utilize"), CommandColor.Orange);
        LocalizedText Hint(string fr, string en) => LocalizedText.Create(l => spent[l] + l.Pick(" : ", ": ") + l.Pick(fr, en));
        if (equipped)
            return [new SheetCommand(new("Ranger", "Put away"), $"stow {item.Id}", Hint("ranger l’arme, ce qui libère sa main", "put the weapon away, freeing its hand"), color)];
        return Equipment.Drawable(fight.ResultingSheet, catalog, item.Id) is not null
            ? [new SheetCommand(new("Dégainer", "Draw"), $"draw {item.Id}", Hint("prendre l’arme dans une main libre", "take the weapon in a free hand"), color)]
            : [];
    }

    private static SheetCommand EquipCommand(string item, bool equipped, bool weapon) => equipped
        ? new SheetCommand(weapon ? new("Ranger", "Put away") : new("Retirer", "Remove"), $"unequip {item}")
        : new SheetCommand(weapon ? new("En main", "Wield") : new("Équiper", "Equip"), $"equip {item}",
            weapon ? new("Range l’arme en main (une arme Légère reste avec une autre arme Légère)", "Puts away the weapon in hand (a Light weapon stays next to another Light weapon)") : null);

    private string ItemLabel(InventoryEntry entry, Language l)
    {
        var item = catalog.Items.GetValueOrDefault(entry.ItemId);
        var name = (item?.Name[l] ?? entry.ItemId) + PactWeapon.Tag(Sheet, entry.ItemId)[l]
            + (Corrosion.Of(Sheet, entry.ItemId) is > 0 and var eaten ? l.Pick($" (rongé : −{eaten}, Réparation l’efface)", $" (eaten away: −{eaten}, Mending removes it)") : "");
        if (item is GearDefinition { Pieces: > 0 } ammunition)
            return Quantity(name, entry.Quantity) + l.Pick($" ({Ammunition.Left(Sheet, ammunition)} restantes)", $" ({Ammunition.Left(Sheet, ammunition)} left)");
        return Quantity(name, entry.Quantity) + (entry.Equipped
            ? Vision.IsLightSource(item) ? l.Pick(" (en main, allumée", " (in hand, lit") + BurnTime(item, l) + ")"
            : item is WeaponDefinition || Equipment.IsHeldGear(item) ? l.Pick(" (en main)", " (in hand)") : l.Pick(" (équipé)", " (equipped)")
            : "");
    }

    private static string Quantity(string name, int quantity) => quantity > 1 ? $"{name} ×{quantity}" : name;

    public LocalizedText? Validate(GmAction action)
    {
        switch (action.Type)
        {
            case RequestCheck:
                if (!TryParseTest(action.GetString("test"), out _, out _, out var tool))
                    return Invalid("test", action.GetString("test"));
                if (tool is not null && Rpg.Game.Rules.Party.ByGroup(action) && PartyMembers.Skip(1).Any())
                    return new("un test d'outil se fait par un seul membre du groupe (« by » = celui qui a l'outil).",
                        "a tool check is made by a single member of the party (\"by\" = who has the tool).");
                if (tool is not null && !Sheet.Inventory.Any(e => e.ItemId == tool.Id))
                    return LocalizedText.Create(l => l.Pick(
                        $"{Sheet.Name} n'a pas {tool.Name[l]} sur lui : sans l'outil, ce test est impossible. Choisis une autre approche (une compétence, une caractéristique seule) ou laisse-le trouver l'outil d'abord.",
                        $"{Sheet.Name} doesn't carry {tool.Name[l]}: without the tool, this check is impossible. Pick another approach (a skill, an ability alone) or let them find the tool first."));
                return IsAttack(action) ?? ValidateRoll(action);

            case RequestSave:
                if (!RulesText.TryParseAbility(action.GetString("ability"), out _))
                    return Invalid("ability", action.GetString("ability"));
                if (!TryParseAgainst(action.GetString("against"), out _))
                    return Invalid("against", action.GetString("against"));
                return IsAttack(action) ?? ValidateRoll(action);

            case GiveItem:
                if (action.GetText("item") is not { } given)
                    return Missing("item");
                if (NotAnItem(given) is { } notAnItem)
                    return notAnItem;
                return action.GetInt("quantity") is >= 1 ? null : Invalid("quantity", action.GetInt("quantity")?.ToString());

            case TakeItem:
            {
                if (action.GetText("item") is not { } name)
                    return Missing("item");
                if (action.GetInt("quantity") is not (>= 1 and var quantity))
                    return Invalid("quantity", action.GetInt("quantity")?.ToString());
                int owned = OwnedQuantity(name);
                if (Ammunition.Of(FindCatalogItem(name)) is { } ammunition)
                    quantity = Ammunition.PiecesNamed(ammunition, name, quantity);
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
                if (action.GetInt("amount") == _fightExperience)
                {
                    // Refused once: if the GM insists, the award is deliberate.
                    var experience = _fightExperience;
                    _fightExperience = null;
                    return new($"Les {experience} PX de ce combat ont déjà été attribués par le moteur : retire cette action award_xp.",
                        $"The {experience} XP of this fight were already awarded by the engine: remove this award_xp action.");
                }
                if (_lostFightExperience is { } lost && lost.Contains(action.GetInt("amount")!.Value))
                {
                    _lostFightExperience = null;
                    return new($"{Sheet.Name} vient de perdre ce combat : ses adversaires n'ont été ni vaincus ni évités, pas de PX pour eux. Retire cette action award_xp (si ces PX récompensent autre chose, renvoie ta réponse telle quelle).",
                        $"{Sheet.Name} just lost this fight: the foes were neither defeated nor avoided, no XP for them. Remove this award_xp action (if these XP reward something else, send your answer again unchanged).");
                }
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
                if (action.GetString("surprise") is { } surprise && ParseSurprise(surprise) is null)
                    return Invalid("surprise", surprise);
                if (action.GetString("cover") is { } cover && ParseCover(cover) is null)
                    return Invalid("cover", cover);
                if (action.GetString("underwater") is { } water && ParseWater(water) is null)
                    return Invalid("underwater", water);
                if (action.GetString("lair") is { } lair && ParseLair(lair) is null)
                    return Invalid("lair", lair);
                // A fight the GM improvises stays within the SRD's High budget for the party (the character and their
                // living companions): models pick strong monsters by name ("Capitaine hobgobelin" for the captain of the
                // watch) and kill a low-level character.
                if (action.GetString("planned") != Srd521GameRules.PlannedFight
                    && Encounters.FindMonster(catalog, name) is { } foe && Group.Budget() is { } budget
                    && foe.Experience * action.GetInt("count")!.Value is var total && total > budget.High)
                    return LocalizedText.Create(l => l.Pick(
                        $"combat trop dangereux pour {Group.Label(l)} : {total} PX d'adversaires, au-delà du budget Élevé ({budget.High} PX). Choisis des adversaires plus faibles ou moins nombreux, ou règle la situation sans combat.",
                        $"fight too dangerous for {Group.Label(l)}: {total} XP of enemies, beyond the High budget ({budget.High} XP). Pick weaker or fewer enemies, or settle the situation without a fight."));
                return Sheet.CurrentHitPoints > 0
                    ? null
                    : new($"{Sheet.Name} est à 0 point de vie et ne peut pas combattre.", $"{Sheet.Name} is at 0 Hit Points and cannot fight.");
            }

            case Rest:
                return ParseRest(action.GetString("kind")) is { } kind
                    ? Rests.CannotRest(Sheet, kind)
                    : Invalid("kind", action.GetString("kind"));

            case CastSpell:
                return PlanCast(action, out _, out _);

            case LightSource:
                return ValidateLightSource(action);

            case UseItem:
                return ValidateUseItem(action, out _);

            case UseAbility:
                return ValidateUseAbility(action, out _, out _);

            case Hazard:
                return ValidateHazard(action, out _);

            case EndCondition:
                return ValidateEndCondition(action, out _);

            case Heal:
                return ValidateHeal(action, out _, out _);

            case Resurrect:
                return ValidateResurrect(action, out _, out _, out _);

            case HeroicInspiration:
                return Sheet.Dead ? new($"{Sheet.Name} est mort.", $"{Sheet.Name} is dead.") : null;

            case Craft:
                return PlanCraft(action, out _);

            default:
                throw new ArgumentException($"Not an SRD 5.2.1 action: {action.Type}.", nameof(action));
        }
    }

    public GmActionResult Apply(GmAction action)
    {
        if (Validate(action) is { } error)
            return new GmActionRejected(error);
        _fightExperience = null;
        _lostFightExperience = null;

        switch (action.Type)
        {
            case RequestCheck or RequestSave:
            {
                var (spec, label) = BuildSpec(action);
                var mode = spec.Situational == RollMode.Normal ? null : spec.Situational.Name();
                bool group = action.Type == RequestCheck && IsGroupCheck(action);
                return new GmRollRequired(LocalizedText.Create(l =>
                    (group ? l.Pick("Test de groupe — ", "Group check — ") : "") + $"{label[l]}{l.Pick($", DD {spec.Dc}", $", DC {spec.Dc}")}"
                    + (mode is null ? "" : $" ({mode[l]})")
                    + (action.GetText("reason") is { } reason ? $" — {reason}" : "")));
            }

            case GiveItem:
            {
                var name = action.GetText("item")!;
                var quantity = action.GetInt("quantity")!.Value;
                if (Ammunition.Of(FindCatalogItem(name)) is { } ammunition)
                {
                    // Ammunition found or bought by the piece: as many arrows as named, not that many quivers.
                    int pieces = Ammunition.PiecesNamed(ammunition, name, quantity);
                    Sheet = Ammunition.AddPieces(Sheet, ammunition, pieces);
                    var pieceName = Ammunition.PieceName(ammunition);
                    return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet obtenu : ", "Item gained: ") + Quantity(pieceName[l], pieces)
                        + l.Pick($" ({Ammunition.Left(Sheet, ammunition)} en tout)", $" ({Ammunition.Left(Sheet, ammunition)} in all)")))
                    {
                        // In the unit the story named them (a place holds "Flèches (20)" ×1 or "Flèches" ×12).
                        ItemsGained = [pieces == quantity ? new ItemCount(pieceName, pieces) : new ItemCount(ammunition.Name, quantity)],
                    };
                }
                if (FindCatalogItem(name) is { } item)
                {
                    Sheet = Sheet with { Inventory = Add(Sheet.Inventory, item.Id, quantity) };
                    return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet obtenu : ", "Item gained: ") + Quantity(item.Name[l], quantity)))
                    {
                        ItemsGained = [new ItemCount(item.Name, quantity)],
                    };
                }
                var stored = Sheet.StoryItems.FirstOrDefault(i => SameName(i.Name, name));
                var storyItems = Sheet.StoryItems.Where(i => i != stored)
                    .Append(stored is null ? new StoryItem(name, quantity) : stored with { Quantity = stored.Quantity + quantity }).ToList();
                Sheet = Sheet with { StoryItems = storyItems };
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Objet obtenu : ", "Item gained: ") + Quantity(name, quantity)))
                {
                    ItemsGained = [new ItemCount(LocalizedText.Invariant(name), quantity)],
                };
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
                var (raised, levelUp) = Advancement.Apply(Sheet, catalog);
                Sheet = raised;
                var companions = Group.ShareExperience();
                var reason = action.GetText("reason");
                return new GmActionApplied(LocalizedText.Create(l =>
                    $"+{amount} {l.Pick("PX", "XP")}" + (reason is null ? "" : $" ({reason})")
                    + l.Pick($", total {Sheet.Experience} PX.", $", total {Sheet.Experience} XP.") + (levelUp is null ? "" : " " + levelUp[l])
                    + (companions == LocalizedText.Empty ? "" : " " + companions[l])));
            }

            case StartCombat:
            {
                var group = EnemyGroup(action);
                var monster = catalog.Monsters[group.MonsterId];
                var surprise = SurpriseOf(action);
                return new GmEncounterRequired(LocalizedText.Create(l => l.Pick("Combat : ", "Fight: ")
                    + (group.Count > 1 ? $"{group.Count} × " : "") + (group.Name is { } npc ? $"{npc}, {monster.Name[l]}" : monster.Name[l]) + $" ({group.Range.Name()[l]})"
                    + (surprise == FightSurprise.None ? "" : ", " + Srd521GameRules.Surprises.First(s => s.Surprise == surprise).Label[l])));
            }

            case CastSpell:
            {
                PlanCast(action, out var plan, out bool self);
                if (CastNeedsRoll(plan!.Spell.Spell) || plan.ScrollCheckDc is not null)
                    return new GmRollRequired(LocalizedText.Create(l => l.Pick("Sort : ", "Spell: ") + CastLabel(plan, action.GetText("target"), self)[l]));
                var cast = (GmActionApplied)CastWithoutRoll(plan, action.GetText("target"), self);
                var meta = ApplyMetamagic(action, plan);
                return meta == LocalizedText.Empty ? cast
                    : new GmActionApplied(LocalizedText.Create(l => cast.Note[l] + meta[l]), LocalizedText.Create(l => (cast.GmReport ?? cast.Note)[l] + meta[l]));
            }

            case LightSource:
                return ApplyLightSource(action);

            case UseItem:
                return ApplyUseItem(action);

            case UseAbility:
                return ApplyUseAbility(action);

            case Hazard:
                return ApplyHazard(action);

            case EndCondition:
                return ApplyEndCondition(action);

            case Heal:
                return ApplyHeal(action);

            case Resurrect:
                return ApplyResurrect(action);

            case HeroicInspiration:
                return GrantHeroicInspiration();

            case Craft:
                return ApplyCraft(action);

            case Rest:
            {
                var stats = Stats();
                if (ParseRest(action.GetString("kind")) == RestKind.Long)
                {
                    var result = Rests.LongRest(stats);
                    Sheet = result.Sheet;
                    return new GmActionApplied(Join(RestText(RestKind.Long, result), Group.Rest(RestKind.Long, null))) { Elapsed = LongRestMinutes };
                }
                // Hit Point Dice to roll (the character's or a companion's): the player confirms, like any roll.
                if ((stats.RemainingHitDice > 0 && Sheet.CurrentHitPoints < stats.MaxHitPoints) || Group.CompanionsNeedHitDice)
                    return new GmRollRequired(LocalizedText.Create(l => RestKind.Short.Name()[l] + l.Pick(
                        $" : dés de vie (d{stats.HitDie}, {stats.RemainingHitDice} restant(s), PV {Sheet.CurrentHitPoints}/{stats.MaxHitPoints})",
                        $": Hit Point Dice (d{stats.HitDie}, {stats.RemainingHitDice} left, HP {Sheet.CurrentHitPoints}/{stats.MaxHitPoints})")));
                var shortRest = Rests.ShortRest(stats, NoDice.Instance);
                Sheet = shortRest.Sheet;
                return new GmActionApplied(Join(RestText(RestKind.Short, shortRest), Group.Rest(RestKind.Short, null))) { Elapsed = ShortRestMinutes };
            }

            default:
                throw new ArgumentException($"Not an SRD 5.2.1 action: {action.Type}.", nameof(action));
        }
    }

    /// <summary>A Short Rest takes 1 hour of game time, a Long Rest 8 hours.</summary>
    public const int ShortRestMinutes = 60, LongRestMinutes = 8 * 60;

    /// <summary>Checks a cast_spell action: known spell, cost, and an effect that can be resolved outside a fight.</summary>
    private LocalizedText? PlanCast(GmAction action, out CastPlan? plan, out bool self)
    {
        plan = null;
        self = IsSelf(action.GetText("target"));
        var stats = Stats();
        if (Spellcasting.Find(catalog, action.GetString("spell")) is not { } spell)
            return LocalizedText.Create(l => l.Pick($"Sort inconnu « {action.GetString("spell")} ». Sorts disponibles : {Spellcasting.Castable(stats, l)}.",
                $"Unknown spell \"{action.GetString("spell")}\". Available spells: {Spellcasting.Castable(stats, l)}."));
        bool fromScroll = action.GetString("mode") is { } modeText && (SameName(modeText, ScrollMode.French) || SameName(modeText, ScrollMode.English));
        if (!fromScroll && ParseCastMode(action.GetString("mode")) is null)
            return Invalid("mode", action.GetString("mode"));
        var mode = fromScroll ? (Ritual: false, SlotLevel: (int?)null) : ParseCastMode(action.GetString("mode"))!.Value;
        if (Sheet.CurrentHitPoints == 0)
            return new($"{Sheet.Name} est à 0 point de vie et ne peut pas lancer de sort.", $"{Sheet.Name} is at 0 Hit Points and cannot cast spells.");
        if (Sheet.WildShapeForm is not null)
            return new($"{Sheet.Name} est sous une Forme sauvage : pas de sorts (« reprendre » pour reprendre sa forme).", $"{Sheet.Name} is in a Wild Shape form: no spells (\"revert\" to change back).");
        if (Sheet.Raging)
            return new($"{Sheet.Name} est en Rage : pas de sorts.", $"{Sheet.Name} is raging: no spells.");
        if (Resurrection.TargetsDead(spell))
            return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} agit sur un mort : utilise l'action « {Resurrect} ».", $"{spell.Name[l]} acts on the dead: use the \"{Resurrect}\" action."));
        if (spell.CastingTime == SpellCastingTime.Reaction)
            return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} se lance en Réaction, pendant un combat.", $"{spell.Name[l]} is cast as a Reaction, during a fight."));
        if (spell.Effect is SpellSmiteEffect)
            return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} se lance en combat, après avoir touché au corps à corps.", $"{spell.Name[l]} is cast in a fight, after a melee hit."));
        bool offensive = spell.Effect is SpellAttackEffect or SpellMissilesEffect or SpellRaysEffect or SpellSaveEffect { Damage: not null } or SpellSaveEffect { Area: not SpellArea.Single };
        if (offensive)
            return LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} est un sort offensif : lancez le combat avec start_combat, le joueur le lancera avec les commandes de combat.",
                $"{spell.Name[l]} is an offensive spell: start the fight with start_combat; the player casts it with the combat commands."));
        if (self && spell.Effect is SpellSpecialEffect { Id: "stabilize" or "command" or "sleep" } or SpellSaveEffect)
            return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} vise une autre créature.", $"{spell.Name[l]} targets another creature."));
        try
        {
            if (mode.SlotLevel is not null && spell.IsCantrip)
                return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} est un sort mineur, sans emplacement : mode « normal ».", $"{spell.Name[l]} is a cantrip, without spell slot: mode \"normal\"."));
            plan = fromScroll ? Spellcasting.PlanScroll(stats, spell) : Spellcasting.Plan(stats, spell, mode.Ritual, mode.SlotLevel);
            if (plan.SelfOnly && !self && plan.Spell.Source is var itemName)
                return LocalizedText.Create(l => l.Pick($"{itemName[l]} ne lance {spell.Name[l]} que sur son porteur.", $"{itemName[l]} casts {spell.Name[l]} only on its wearer."));
            return CheckMetamagic(action, stats);
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    /// <summary>The cast_spell action's Metamagic option (its id), or null for none (or missing).</summary>
    private static (string Id, LocalizedText Name, int Cost)? MetamagicOf(GmAction action) =>
        action.GetString("metamagic") is { } text && !SameName(text, NoMetamagic.French) && !SameName(text, NoMetamagic.English)
            ? Combat.Fight.MetamagicOptions.Where(o => SameName(text, o.Name.French) || SameName(text, o.Name.English) || o.Words.Contains(RulesText.Normalize(text)))
                .Select(o => ((string, LocalizedText, int)?)(o.Id, o.Name, o.Cost)).FirstOrDefault() ?? ("?", LocalizedText.Invariant(text), 0)
            : null;

    /// <summary>A Metamagic option outside fights: a Sorcerer's, one that matters outside fights, with the Sorcery Points.</summary>
    private static LocalizedText? CheckMetamagic(GmAction action, CharacterStats stats)
    {
        if (MetamagicOf(action) is not { } meta)
            return null;
        if (stats.SorceryPoints is not { } points)
            return new($"{stats.Sheet.Name} n'a pas de Métamagie.", $"{stats.Sheet.Name} has no Metamagic.");
        if (!FieldMetamagic.Contains(meta.Id))
            return LocalizedText.Create(l => l.Pick($"Métamagie hors combat : {string.Join(", ", Combat.Fight.MetamagicOptions.Where(o => FieldMetamagic.Contains(o.Id)).Select(o => o.Name[l]))} ; « {meta.Name[l]} » ne sert qu'en combat.",
                $"Metamagic outside fights: {string.Join(", ", Combat.Fight.MetamagicOptions.Where(o => FieldMetamagic.Contains(o.Id)).Select(o => o.Name[l]))}; \"{meta.Name[l]}\" only matters in a fight."));
        if (!stats.Metamagic.Contains(meta.Id))
            return LocalizedText.Create(l => l.Pick($"{stats.Sheet.Name} ne connaît pas {meta.Name[l]}.", $"{stats.Sheet.Name} doesn’t know {meta.Name[l]}."));
        if (stats.RemainingUses(points) < meta.Cost)
            return new("Pas assez de points de sorcellerie.", "Not enough Sorcery Points.");
        return null;
    }

    /// <summary>
    /// Pays the cast's Metamagic (Sorcery Points) and applies it: Extended Spell doubles the duration of the lasting effect;
    /// Subtle and Distant Spell are for the GM to narrate. Returns the note, empty without Metamagic.
    /// </summary>
    private LocalizedText ApplyMetamagic(GmAction action, CastPlan plan)
    {
        if (MetamagicOf(action) is not { } meta || Stats().SorceryPoints is not { } points)
            return LocalizedText.Empty;
        Sheet = Sheet.WithExpendedUse(points.Id, meta.Cost);
        var spellId = plan.Spell.Spell.Id;
        if (meta.Id == "extended" && Sheet.MinutesLeft(TimedEffect.OfSpell(spellId)) is { } minutes)
            Sheet = Sheet.WithEffect(new TimedEffect(TimedEffect.OfSpell(spellId), EffectEnd.Timer, minutes * 2));
        int left = Stats().RemainingUses(points);
        return LocalizedText.Create(l => " " + meta.Name[l] + meta.Id switch
        {
            "extended" => l.Pick(" : durée doublée", ": duration doubled"),
            "subtle" => l.Pick(" : sans composantes verbales, somatiques ni matérielles (personne ne voit qu'un sort est lancé)", ": no Verbal, Somatic or Material components (nobody sees a spell being cast)"),
            _ => l.Pick(" : portée doublée (contact : 9 m)", ": range doubled (touch: 30 feet)"),
        } + l.Pick($" ({meta.Cost} point(s) de sorcellerie, {left} restant(s)).", $" ({meta.Cost} Sorcery Point(s), {left} left)."));
    }

    /// <summary>Words announcing a spell in a player's input (normalized, either language).</summary>
    private static readonly HashSet<string> SleepWords = new(StringComparer.Ordinal)
    {
        "dors", "dort", "dormir", "dormons", "endors", "endormir", "sommeil", "nuit", "sleep", "sleeps", "sleeping", "night", "overnight",
    };

    private static readonly HashSet<string> CastingWords = new(StringComparer.Ordinal)
    {
        "lance", "lancer", "lances", "lancez", "jette", "jeter", "jettes", "incante", "incanter", "invoque", "sort", "sorts",
        "cast", "casts", "casting", "spell", "spells",
    };

    /// <summary>
    /// A spell the character can cast outside a fight, named in the player's input along with a casting word ("je lance
    /// Armure du mage et je descends…"), but neither cast by the answer (cast_spell) nor left for later: small models forget it
    /// when the sentence also moves the character. A fight started by the answer covers it (spells are cast with the fight's
    /// commands).
    /// </summary>
    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining)
    {
        var words = Words(playerInput);
        // "I sleep until morning" taken as a Short Rest (the model saw "bind my wounds" in the same sentence).
        if (words.Any(SleepWords.Contains) && actions.Any(a => a.Type == Rest && ParseRest(a.GetString("kind")) == RestKind.Short)
            && !actions.Any(a => a.Type == Rest && ParseRest(a.GetString("kind")) == RestKind.Long))
            return LocalizedText.Create(l => l.Pick(
                $"le joueur dort : une nuit de sommeil est un repos long (rest « nuit de sommeil (repos long) »), pas un repos court. S'il ne fait qu'une courte pause, renvoie ta réponse telle quelle.",
                $"the player sleeps: a night's sleep is a Long Rest (rest \"night's sleep (long rest)\"), not a Short Rest. If they only take a short break, send your answer again unchanged."));
        if (MissedRest(words, actions, remaining) is { } rest)
            return rest;
        var companions = Group.LivingCompanions.Select(c => c.Character).ToList();
        if (companions.Count == 0)
            return MissedOwn(words, actions, remaining);
        // With companions, each clause of the input is the deed of the companion it names ("Mira, allume ta lampe",
        // "je bois ma potion puis Mira lance Bénédiction"), the others the character's; each is checked against the
        // actions done by that member ("by").
        var heroWords = new List<string>();
        var theirWords = companions.ToDictionary(c => c, _ => new List<string>());
        foreach (var clause in Clauses(playerInput))
        {
            var named = companions.FirstOrDefault(c => Words(c.Name) is { Length: > 0 } name && clause.Contains(name[0]));
            (named is null ? heroWords : theirWords[named]).AddRange(clause);
        }
        if (heroWords.Count > 0 && MissedOwn([.. heroWords], ActionsBy(this, actions), remaining) is { } own)
            return own;
        foreach (var companion in companions)
            if (theirWords[companion].Count > 0 && companion.MissedOwn([.. theirWords[companion]], ActionsBy(companion, actions), remaining) is { } theirs)
                return LocalizedText.Create(l => theirs[l] + l.Pick(
                    $" C'est {companion.Name} qui agit : « {GmAction.ActorParameter} » = « {companion.Name} ».",
                    $" {companion.Name} is the one acting: \"{GmAction.ActorParameter}\" = \"{companion.Name}\"."));
        return null;
    }

    /// <summary>Words joining two deeds in a player's input ("je bois ma potion puis Mira lance…").</summary>
    private static readonly HashSet<string> ClauseWords = new(StringComparer.Ordinal) { "et", "puis", "ensuite", "pendant", "and", "then", "while" };

    /// <summary>The input split into clauses (sentences, then "et"/"puis"/"and"/"then"), as normalized words.</summary>
    private static IEnumerable<string[]> Clauses(string text)
    {
        foreach (var sentence in text.Split(['.', ';', '!', '?', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var clause = new List<string>();
            foreach (var word in Words(sentence))
            {
                if (ClauseWords.Contains(word))
                {
                    if (clause.Count > 0)
                        yield return [.. clause];
                    clause.Clear();
                }
                else
                    clause.Add(word);
            }
            if (clause.Count > 0)
                yield return [.. clause];
        }
    }

    /// <summary>
    /// The actions done by <paramref name="member"/>: those whose "by" names them (no "by": the character's), and the
    /// fights started (they cover any intent, done with the fight's commands).
    /// </summary>
    private IReadOnlyList<GmAction> ActionsBy(Srd521PlayerCharacter member, IReadOnlyList<GmAction> actions) => actions
        .Where(a => a.Type == StartCombat || (a.GetText(GmAction.ActorParameter) is { } by
            ? SameName(by, member.Name) || SameName(by, member.Name.Split(' ')[0])
            : member == this))
        .ToList();

    /// <summary>What this member was asked to do with their own things and spells (a light, a consumable, a spell), without its action.</summary>
    private LocalizedText? MissedOwn(string[] words, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining) =>
        MissedLight(words, actions) ?? MissedConsumable(words, actions, remaining) ?? MissedSpell(words, actions, remaining);

    /// <summary>A spell the member can cast outside a fight, named with a casting word, neither cast nor left for later.</summary>
    private LocalizedText? MissedSpell(string[] words, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining)
    {
        if (!words.Any(CastingWords.Contains) || actions.Any(a => a.Type == StartCombat))
            return null;
        var cast = actions.Where(a => a.Type == CastSpell).Select(a => Spellcasting.Find(catalog, a.GetString("spell"))).OfType<SpellDefinition>().ToHashSet();
        var later = remaining.Select(Words).ToList();
        var missed = Stats().Spells.Select(s => s.Spell)
            .Where(s => s.CastingTime != SpellCastingTime.Reaction)
            .Distinct()
            .Where(s => Names(s).Any(name => Contains(words, name, skipItems: true)))
            .Where(s => !cast.Contains(s) && !later.Any(r => Names(s).Any(name => Contains(r, name))))
            .ToList();
        if (missed.Count == 0)
            return null;
        return LocalizedText.Create(l =>
        {
            var names = string.Join(", ", missed.Select(s => l.Pick($"« {s.Name[l]} »", $"\"{s.Name[l]}\"")));
            return l.Pick(
                $"le joueur lance {names} : ajoute l'action {CastSpell} (ou mets le sort dans « remaining » s'il vient après un jet, un combat ou un changement de scène). Si le personnage ne lance pas ce sort, renvoie ta réponse telle quelle.",
                $"the player casts {names}: add the {CastSpell} action (or put the spell in \"remaining\" if it comes after a roll, a fight or a scene change). If the character does not cast this spell, send your answer again unchanged.");
        });

        static IEnumerable<string[]> Names(SpellDefinition spell) => [Words(spell.Name.French), Words(spell.Name.English)];
    }

    /// <summary>Pronouns before a reflexive "reposer" ("je me repose", "se reposer"): "reposer le calice" puts it back.</summary>
    private static readonly HashSet<string> ReflexiveWords = new(StringComparer.Ordinal) { "me", "m", "se", "s", "nous", "te", "t", "vous" };

    /// <summary>Words before "repos" meaning a rest ("un peu de repos", "un court repos"; not "rendre le repos aux morts").</summary>
    private static readonly HashSet<string> RestArticleWords = new(StringComparer.Ordinal) { "un", "petit", "court", "long", "de", "du" };

    private static readonly HashSet<string> RecoverVerbs = new(StringComparer.Ordinal)
    {
        "recuperer", "recupere", "recuperes", "recuperons", "recuperez", "reprendre", "reprends", "reprend", "reprenons", "reprenez",
        "retrouver", "retrouve", "retrouvons", "regain", "regains", "catch", "recover", "recovers",
    };

    private static readonly HashSet<string> StrengthWords = new(StringComparer.Ordinal)
    {
        "force", "forces", "energie", "energies", "souffle", "strength", "energy", "breath",
    };

    /// <summary>
    /// Whether the player's input announces a rest, even without the word ("je me repose", "récupérer un peu d'énergie",
    /// "panser mes blessures", "take a short rest"), in either language.
    /// </summary>
    private static bool AnnouncesRest(string[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            var before = i > 0 ? words[i - 1] : "";
            var after = i + 1 < words.Length ? words[i + 1] : "";
            if (word is "reposer" or "repose" or "reposes" or "reposons" or "reposez" && ReflexiveWords.Contains(before))
                return true;
            if (word == "repos" && (RestArticleWords.Contains(before) || after is "court" or "long"))
                return true;
            if (word is "pause" or "breather" or "resting" or "recuperate" or "panse" or "panser" or "pansons" or "pansez")
                return true;
            if (word == "rest" && before is "i" or "we" or "to" or "a" or "short" or "long" or "and" or "me")
                return true;
        }
        return AnnouncesSleep(words) || words.Any(RecoverVerbs.Contains) && words.Any(StrengthWords.Contains);
    }

    /// <summary>Whether the character goes to sleep ("je vais me coucher", "I go to bed"; not the Sleep spell, nor putting goblins to sleep).</summary>
    private static bool AnnouncesSleep(string[] words) => words.Select((word, i) => (word, before: i > 0 ? words[i - 1] : "")).Any(w =>
        w.word is "dors" or "dormir" or "dormons"
        || w.word == "coucher" && ReflexiveWords.Contains(w.before)
        || w.word is "sleep" && w.before is "i" or "we" or "to" or "and"
        || w.word == "bed" && w.before == "to");

    /// <summary>
    /// A rest the player announces ("je récupère un peu avant de repartir") that the answer narrates without the rest action or
    /// decision: the character would heal in the story only. Only while something is to be recovered by the party (Hit
    /// Points, a feature's uses — the companions rest along), or for a night's sleep, whose hours pass anyway; a fight started by the answer or a rest left for later covers it.
    /// </summary>
    private LocalizedText? MissedRest(string[] words, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining)
    {
        if (!AnnouncesRest(words) || actions.Any(a => a.Type is Rest or StartCombat) || remaining.Any(r => AnnouncesRest(Words(r))))
            return null;
        // "A drink before going to bed": the night is still to come.
        bool sleepsNow = AnnouncesSleep(words) && !words.Any(w => w is "avant" or "before");
        if (!sleepsNow && PartyMembers.All(m => m.Sheet.CurrentHitPoints >= m.Stats().MaxHitPoints && m.Sheet.ExpendedHitDice == 0 && m.Sheet.ExpendedUses.Values.All(v => v == 0)))
            return null;
        return LocalizedText.Create(l => l.Pick(
            $"le joueur se repose : choisis la valeur de « {Rest} » qui correspond (« pause d'une heure (repos court) », « nuit de sommeil (repos long) ») pour que le moteur applique la récupération et fasse passer le temps — ne la raconte pas sans elle. Si ce n'est qu'un court instant ou si un danger l'interrompt, renvoie ta réponse telle quelle.",
            $"the player rests: pick the matching \"{Rest}\" value (\"one-hour break (short rest)\", \"night's sleep (long rest)\") so that the engine applies the recovery and moves the clock — do not narrate it without it. If it is only a brief moment or a danger interrupts it, send your answer again unchanged."));
    }

    /// <summary>Normalized words of a text (accents and case ignored; apostrophes and punctuation separate words).</summary>
    private static string[] Words(string text) =>
        text.Split((char[])[' ', '\'', '’', ',', '.', ';', ':', '!', '?', '(', ')', '«', '»', '"', '-', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(RulesText.Normalize)
            .Where(w => w.Length > 0)
            .ToArray();

    /// <summary>Items named after a spell's effect ("potion de soins", "scroll of …"): not a casting.</summary>
    private static readonly HashSet<string> ItemWords = new(StringComparer.Ordinal)
    {
        "potion", "potions", "fiole", "fioles", "elixir", "elixirs", "parchemin", "parchemins", "baguette", "onguent", "baume",
        "vial", "vials", "scroll", "scrolls", "wand", "salve",
    };

    private static readonly HashSet<string> OfWords = new(StringComparer.Ordinal) { "de", "d", "du", "des", "of" };

    /// <summary>
    /// Whether <paramref name="words"/> contains <paramref name="name"/> as consecutive words; with <paramref name="skipItems"/>,
    /// an occurrence naming an item ("potion de soins", "scroll of …") does not count.
    /// </summary>
    private static bool Contains(string[] words, string[] name, bool skipItems = false)
    {
        if (name.Length == 0)
            return false;
        for (int i = 0; i + name.Length <= words.Length; i++)
            if (words.AsSpan(i, name.Length).SequenceEqual(name) && !(skipItems && NamesItem(words, i)))
                return true;
        return false;

        static bool NamesItem(string[] words, int i) =>
            i >= 1 && ItemWords.Contains(words[i - 1])
            || i >= 2 && OfWords.Contains(words[i - 1]) && ItemWords.Contains(words[i - 2]);
    }

    /// <summary>Spells whose outcome needs dice: healing, or a creature's saving throw.</summary>
    private static bool CastNeedsRoll(SpellDefinition spell) =>
        spell.Effect is SpellHealEffect or SpellSaveEffect or SpellSpecialEffect { Id: "command" or "sleep" or "false-life" };

    private bool IsSelf(string? target) =>
        target is null || SameName(target, SelfTarget.French) || SameName(target, SelfTarget.English)
        || RulesText.Normalize(target) is "soi" or "moi" or "moimeme" or "self" or "myself" or "me" || SameName(target, Sheet.Name);

    private static (bool Ritual, int? SlotLevel)? ParseCastMode(string? text) =>
        text is null ? null : CastModes.Where(m => SameName(text, m.Label.French) || SameName(text, m.Label.English))
            .Select(m => ((bool, int?)?)(m.Ritual, m.SlotLevel)).FirstOrDefault();

    /// <summary>
    /// The members of the party a spell's target names ("Mira", "Mira et Thorin", "Thorin, Mira"), the caster included when
    /// named; as many as the spell takes (Bless, Aid: three, one more per slot level above for Bless). Empty when it names none.
    /// </summary>
    private List<Srd521PlayerCharacter> PartyTargets(string? target, SpellDefinition spell)
    {
        if (target is null || !HasCompanions)
            return [];
        var names = System.Text.RegularExpressions.Regex.Split(target, @"\s*(?:,|;|\bet\b|\band\b|&)\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Where(n => n.Length > 0).ToList();
        var members = names.Select(n => IsSelf(n) ? this : PartyMember(n)).ToList();
        if (members.Count == 0 || members.Any(m => m is null))
            return [];
        int count = spell.Id is "bless" or "aid" ? 3 : 1;
        return [.. members.OfType<Srd521PlayerCharacter>().Distinct().Take(count)];
    }

    /// <summary>
    /// A lasting spell cast on members of the party: each receives its effect (<see cref="Spellcasting.Receive"/>, Aid's Hit
    /// Points), the caster keeps up the Concentration — and has the effect only if they are among the targets.
    /// </summary>
    private GmActionResult CastOnAllies(CastPlan plan, IReadOnlyList<Srd521PlayerCharacter> allies, string? target, bool hadEffect, bool hadAid)
    {
        var spell = plan.Spell.Spell;
        bool selfToo = allies.Contains(this);
        if (!selfToo)
            Sheet = Spellcasting.CastOnAnother(Sheet, spell, hadEffect);
        else if (spell.Id == "aid" && !hadAid)
            Sheet = Sheet with { CurrentHitPoints = Sheet.CurrentHitPoints + Spellcasting.AidHitPointsOf(Sheet, catalog) };
        var lines = new List<LocalizedText>();
        foreach (var ally in allies.Where(a => a != this))
        {
            // Warding Bond cast again on either creature ends the previous bond.
            ally.Sheet = Spellcasting.Receive(ally.Sheet, plan, Sheet.Name, catalog);
            var stats = ally.Stats();
            lines.Add(spell.Id switch
            {
                "aid" => LocalizedText.Create(l => l.Pick($" {ally.Name} : PV {ally.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}.", $" {ally.Name}: HP {ally.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}.")),
                "shield-of-faith" or "haste" or "warding-bond" or "mage-armor" or "barkskin" => LocalizedText.Create(l => l.Pick($" {ally.Name} : CA {stats.ArmorClass.Total}.", $" {ally.Name}: AC {stats.ArmorClass.Total}.")),
                _ => LocalizedText.Create(l => $" {ally.Name}" + l.Pick(" en bénéficie.", " benefits from it.")),
            });
        }
        if (selfToo)
            lines.Insert(0, LocalizedText.Create(l => l.Pick($" {Sheet.Name} en bénéficie aussi.", $" {Sheet.Name} benefits too.")));
        var note = LocalizedText.Create(l => l.Pick("Sort lancé : ", "Spell cast: ") + CastLabel(plan, target, self: false)[l] + "." + string.Concat(lines.Select(x => x[l])));
        return new GmActionApplied(note, LocalizedText.Create(l => note[l] + $" {spell.Description[l]}"));
    }

    private LocalizedText CastLabel(CastPlan plan, string? target, bool self) => LocalizedText.Create(l =>
        $"{plan.Spell.Spell.Name[l]} ({plan.CostText[l]})" + (self ? "" : l.Pick($" sur {target}", $" on {target}")));

    /// <summary>
    /// Casts a spell without dice: the cost is paid, a lasting effect is recorded, the GM gets the description. No random
    /// source reaches here (<see cref="Apply(GmAction)"/> carries none by design), so Boon of Spell Recall's 1d4 (otherwise
    /// in <see cref="Spellcasting.Cast"/>) does not apply to a spell slot spent this way.
    /// </summary>
    private GmActionResult CastWithoutRoll(CastPlan plan, string? target, bool self)
    {
        bool hadAid = Sheet.ActiveSpells.Contains("aid");
        bool hadEffect = Sheet.ActiveSpells.Contains(plan.Spell.Spell.Id);
        Sheet = Spellcasting.Cast(Sheet, plan);
        var spell = plan.Spell.Spell;
        // On members of the party: the effect goes on their sheets, the caster keeps up the Concentration.
        if (!self && Spellcasting.AllyEffects.Contains(spell.Id) && PartyTargets(target, spell) is { Count: > 0 } allies)
            return CastOnAllies(plan, allies, target, hadEffect, hadAid);
        // On another creature, a lasting effect is not the character's (Bless excepted: it can include the caster; Light: its
        // target is an object, the character's or near them).
        if (!self && spell.Id is not ("bless" or "light") && !hadEffect)
            Sheet = Spellcasting.EndEffect(Sheet, spell.Id);
        LocalizedText? restored = null;
        if (self && spell.Effect is SpellSpecialEffect { Id: "aid" } && !hadAid)
            Sheet = Sheet with { CurrentHitPoints = Sheet.CurrentHitPoints + Spellcasting.AidHitPointsOf(Sheet, catalog) };
        if (self && spell.Effect is SpellSpecialEffect { Id: "lesser-restoration" }
            && Spellcasting.RestorableConditions.FirstOrDefault(Sheet.ActiveConditions.Contains) is var condition && Sheet.ActiveConditions.Contains(condition))
        {
            Sheet = Sheet.WithoutCondition(condition);
            restored = LocalizedText.Create(l => l.Pick($" Fin de l’état {RulesText.Name(condition)[l]}.", $" The {RulesText.Name(condition)[l]} condition ends."));
        }
        // Remove Curse on the character or a member of the party: their curses end (on anyone else: the GM's end_condition).
        if (spell.Effect is SpellSpecialEffect { Id: "remove-curse" } && (self ? this : PartyMember(target)) is { } touched)
        {
            var (lifted, ended) = Curses.Lift(touched.Sheet);
            touched.Sheet = lifted;
            restored = ended is null ? new LocalizedText($" {touched.Name} n’était sous le coup d’aucune malédiction.", $" {touched.Name} had no curse.")
                : LocalizedText.Create(l => $" {touched.Name} — {ended[l]}");
        }
        // Mending on a weapon or armor of the party eaten away by a monster: its penalty goes.
        if (spell.Effect is SpellSpecialEffect { Id: "mending" } && target is not null)
            foreach (var member in PartyMembers)
                if (Equipment.FindOwned(member.Sheet, catalog, target) is { } item && Corrosion.Mend(member.Sheet, item.Id) is { } mended)
                {
                    member.Sheet = mended;
                    restored = LocalizedText.Create(l => l.Pick($" {item.Name[l]} ({member.Name}) n’a plus de malus.", $" {item.Name[l]} ({member.Name}) has no penalty any more."));
                    break;
                }
        var effect = spell.Effect is SpellSpecialEffect special ? special.Id switch
        {
            "remove-curse" or "mending" => restored ?? LocalizedText.Empty,
            "guidance" when self => new LocalizedText(" Assistance : +1d4 au prochain test de caractéristique.", " Guidance: +1d4 to the next ability check."),
            "mage-armor" when self => LocalizedText.Create(l => l.Pick($" CA {Stats().ArmorClass.Total}.", $" AC {Stats().ArmorClass.Total}.")),
            "shield-of-faith" when self => LocalizedText.Create(l => l.Pick($" CA {Stats().ArmorClass.Total}.", $" AC {Stats().ArmorClass.Total}.")),
            "bless" when self => new LocalizedText(" Bénédiction : +1d4 aux jets d’attaque et de sauvegarde.", " Bless: +1d4 to attack rolls and saving throws."),
            "aid" when self => LocalizedText.Create(l => l.Pick($" PV {Sheet.CurrentHitPoints}/{Stats().MaxHitPoints} (+{Spellcasting.AidHitPointsOf(Sheet, catalog)} pendant 8 heures).",
                $" HP {Sheet.CurrentHitPoints}/{Stats().MaxHitPoints} (+{Spellcasting.AidHitPointsOf(Sheet, catalog)} for 8 hours).")),
            "haste" when self => LocalizedText.Create(l => l.Pick($" CA {Stats().ArmorClass.Total}, Vitesse doublée (Concentration, 1 minute).",
                $" AC {Stats().ArmorClass.Total}, Speed doubled (Concentration, 1 minute).")),
            "enlarge-reduce" when self => new LocalizedText(" Agrandissement : taille supérieure d’une catégorie, Avantage aux tests et jets de sauvegarde de Force, +1d4 dégâts avec les armes et à mains nues (Concentration, 1 minute).",
                " Enlarge: one size category larger, Advantage on Strength checks and saving throws, +1d4 damage with weapons and Unarmed Strikes (Concentration, 1 minute)."),
            Spellcasting.FlyEffect when self => new LocalizedText(" Vitesse de vol de 18 m, vol stationnaire (Concentration, 10 minutes).", " Fly Speed of 60 feet, can hover (Concentration, 10 minutes)."),
            "foresight" => new LocalizedText(" Avantage à tous les Tests d20 ; les adversaires ont le Désavantage à leurs jets d’attaque contre la cible (8 heures).",
                " Advantage on all D20 Tests; enemies have Disadvantage on attack rolls against the target (8 hours)."),
            Spellcasting.SeeInvisibilityEffect => new LocalizedText(" Le personnage voit les créatures et objets Invisibles comme s’ils étaient visibles (1 heure).",
                " The character sees Invisible creatures and objects as if they were visible (1 hour)."),
            "lesser-restoration" when self => restored ?? new LocalizedText(" Aucun état à guérir.", " No condition to end."),
            "invisibility" when self => new LocalizedText(" Le personnage est Invisible jusqu’à ce qu’il attaque, inflige des dégâts ou lance un sort (Concentration, 1 heure).",
                " The character is Invisible until they attack, deal damage or cast a spell (Concentration, 1 hour)."),
            "light" => new LocalizedText(" L’objet diffuse une Lumière vive sur 6 m et une Lumière faible sur 6 m de plus (1 heure).",
                " The object sheds Bright Light in a 20-foot radius and Dim Light for an additional 20 feet (1 hour)."),
            "goodberry" => new LocalizedText(" Dix baies : chacune rend 1 point de vie (action Bonus) et nourrit pour une journée.", " Ten berries: each restores 1 Hit Point (Bonus Action) and nourishes for a day."),
            _ => LocalizedText.Empty,
        } : LocalizedText.Empty;
        if (spell.Effect is SpellSpecialEffect { Id: "goodberry" })
            Sheet = Sheet with { Inventory = Add(Sheet.Inventory, "goodberry", 10) };
        var note = LocalizedText.Create(l => l.Pick("Sort lancé : ", "Spell cast: ") + CastLabel(plan, target, self)[l] + "." + effect[l]);
        var report = LocalizedText.Create(l => note[l] + $" {spell.Description[l]}");
        // Find Steed: the Otherworldly Steed of the slot's level joins the party (replacing the previous one).
        if (spell.Effect is SpellSpecialEffect { Id: "find-steed" })
            return new GmActionApplied(LocalizedText.Create(l => note[l] + l.Pick(" La monture rejoint le groupe et combat à ses côtés.", " The steed joins the party and fights at its side.")), report)
            {
                Summons = new SummonedFollower("find-steed:" + Sheet.Id,
                    LocalizedText.Create(l => l.Pick($"Monture de {Sheet.Name}", $"{Sheet.Name}’s Steed")),
                    LocalizedText.Create(l => l.Pick("Monture d’outre-monde céleste, loyale, appelée par le sort Appel de destrier ; disparaît à 0 PV.",
                        "A loyal celestial Otherworldly Steed, called by the Find Steed spell; disappears at 0 HP.")),
                    Summons.SteedId(plan.SlotLevel)),
            };
        return new GmActionApplied(note, report);
    }

    /// <summary>Rolls a spell with dice (healing, a creature's save) outside a fight, after the player confirmed.</summary>
    private GmRollResolution CastWithRoll(GmAction action, IRandomSource random)
    {
        PlanCast(action, out var plan, out bool self);
        var stats = Stats();
        var spell = plan!.Spell.Spell;
        var target = action.GetText("target");
        var label = CastLabel(plan, target, self);
        // A scroll of a spell beyond the reader's slots: an ability check decides whether it is cast.
        if (plan.ScrollCheckDc is { } scrollDc)
        {
            var result = D20TestResolver.Resolve(stats.BuildTest(D20TestSpec.Check(plan.Spell.Ability, scrollDc)), random);
            var described = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Test {RulesText.OfAbility(plan.Spell.Ability)} (parchemin)", $"{RulesText.Name(plan.Spell.Ability)[l]} check (scroll)")));
            if (result.Success != true)
            {
                Sheet = Equipment.Remove(Sheet, plan.ScrollId!);
                var lost = LocalizedText.Create(l => label[l] + l.Pick(" : ", ": ") + described[l]
                    + l.Pick(" — le sort s'efface du parchemin sans effet.", " — the spell vanishes from the scroll with no effect."));
                return new GmRollResolution(lost, lost, false);
            }
            if (!CastNeedsRoll(spell))
            {
                var cast = CastWithoutRoll(plan, target, self) as GmActionApplied;
                var done = LocalizedText.Create(l => described[l] + " — " + cast!.Note[l]);
                return new GmRollResolution(done, LocalizedText.Create(l => described[l] + " — " + (cast!.GmReport ?? cast.Note)[l]), true);
            }
            label = LocalizedText.Create(l => described[l] + " — " + CastLabel(plan, target, self)[l]);
        }
        Sheet = Spellcasting.Cast(Sheet, plan, stats, random);

        var metamagic = ApplyMetamagic(action, plan);
        if (metamagic != LocalizedText.Empty)
        {
            var spoken = label;
            label = LocalizedText.Create(l => spoken[l] + metamagic[l]);
        }
        if (spell.Effect is SpellHealEffect heal)
        {
            // The same healing as in fights (Fight.HealSpell): Supreme Healing maxes the dice.
            var healing = heal.Healing(plan);
            var (rolled, dice) = healing.Roll(random, stats.SupremeHealingSource is not null);
            int modifier = heal.AddModifier ? stats.AbilityModifier(plan.Spell.Ability) : 0;
            int disciple = Spellcasting.DiscipleOfLife(stats, plan);
            int amount = HealEffect.Amount(rolled, modifier) + disciple;
            int healed = amount;
            var member = self ? null : PartyMember(target);
            if (self)
                healed = ReceiveHealing(amount);
            else if (member is not null)
                healed = member.ReceiveHealing(amount);
            // Blessed Healer: the caster regains 2 + the slot's level when a slot spell heals someone else.
            int blessed = !self && stats.BlessedHealerSource is not null && plan.Cost == CastCost.Slot ? ReceiveHealing(2 + plan.SlotLevel) : 0;
            var detail = LocalizedText.Create(l => label[l] + l.Pick(" : ", ": ") + $"{healing.Dice} {dice} {RulesText.Signed(modifier)}" + (blessed > 0 ? l.Pick($" (Guérisseur béni : +{blessed} PV pour le lanceur)", $" (Blessed Healer: +{blessed} HP for the caster)") : "") + (disciple > 0 ? l.Pick($" +{disciple} Disciple de la Vie", $" +{disciple} Disciple of Life") : "") + $" = {amount}"
                + (self ? (Sheet.CannotRegainHitPoints ? HealedText(this, healed)[l] : l.Pick($" → +{healed} PV ({Sheet.CurrentHitPoints}/{stats.MaxHitPoints}).", $" → +{healed} HP ({Sheet.CurrentHitPoints}/{stats.MaxHitPoints})."))
                    : member is not null ? HealedText(member, healed)[l]
                    : l.Pick($" points de vie rendus à {target}.", $" Hit Points restored to {target}.")));
            return new GmRollResolution(detail, detail, null);
        }

        if (spell.Effect is SpellSpecialEffect { Id: "false-life" })
        {
            var (amount, dice) = Spellcasting.FalseLife(plan, random);
            Sheet = Sheet with { TemporaryHitPoints = TemporaryHitPointsEffect.Keep(Sheet.TemporaryHitPoints, amount) };
            var gained = LocalizedText.Create(l => label[l] + l.Pick($" : {dice} = {amount} points de vie temporaires ({Sheet.TemporaryHitPoints}).",
                $": {dice} = {amount} Temporary Hit Points ({Sheet.TemporaryHitPoints})."));
            return new GmRollResolution(gained, gained, null);
        }

        // A creature's saving throw (Charm Person, Command, Sleep): NPCs have no statistics, they save with +0.
        var ability = spell.Effect is SpellSaveEffect save ? save.Ability : Abilities.Ability.Wisdom;
        int dc = plan.FixedDc ?? stats.SpellSaveDc(plan.Spell.Ability);
        int d20 = random.NextInt(1, 20);
        bool resisted = d20 >= dc;
        var outcome = LocalizedText.Create(l => label[l] + l.Pick(
            $" : jet de sauvegarde {RulesText.OfAbility(ability)} {RulesText.Of(target ?? "")} : [{d20}] contre DD {dc} → {(resisted ? "RÉUSSITE, le sort n’a pas d’effet" : "ÉCHEC, le sort fait effet")}.",
            $": {target}'s {RulesText.Name(ability)[l]} saving throw: [{d20}] vs DC {dc} → {(resisted ? "SUCCESS, the spell has no effect" : "FAILURE, the spell takes effect")}."));
        var report = LocalizedText.Create(l => outcome[l] + $" {spell.Description[l]}");
        return new GmRollResolution(outcome, report, !resisted);
    }

    private static LocalizedText RestText(RestKind kind, RestResult result) =>
        LocalizedText.Create(l => kind.Name()[l] + l.Pick(" terminé.\n", " finished.\n") + result.Text[l]);

    /// <summary>For a Short Rest spending no Hit Point Die.</summary>
    internal sealed class NoDice : IRandomSource
    {
        public static readonly NoDice Instance = new();
        public int NextInt(int minInclusive, int maxInclusive) => throw new InvalidOperationException("No roll expected.");
    }

    public GmRollResolution Roll(GmAction action, IRandomSource random) => Roll(action, random, mayHold: true);

    /// <summary>A check the whole party makes together (<see cref="Rpg.Game.Rules.Party.ByGroup"/>), with at least one companion alive.</summary>
    private bool IsGroupCheck(GmAction action) => Rpg.Game.Rules.Party.ByGroup(action) && PartyMembers.Skip(1).Any();

    /// <summary>
    /// A group check: every living member of the party makes the check with their own sheet; the party succeeds if at least
    /// half of them do (the game's rule, as for a group's Stealth on a journey — the SRD sets none). No roll is held for a
    /// choice of Heroic Inspiration (a member's Inspiration still rerolls their own failure as they prefer).
    /// </summary>
    private GmRollResolution GroupCheck(GmAction action, IRandomSource random)
    {
        var results = PartyMembers.ToList().Select(m => (Member: m, Result: m.Roll(action, random, mayHold: false, group: false))).ToList();
        int successes = results.Count(r => r.Result.Success == true);
        bool success = successes * 2 >= results.Count;
        var (spec, label) = BuildSpec(action);
        var reason = action.GetText("reason");
        var detail = LocalizedText.Create(l => l.Pick("Test de groupe — ", "Group check — ") + label[l] + l.Pick($" DD {spec.Dc} : ", $" DC {spec.Dc}: ")
            + string.Join(" ; ", results.Select(r => $"{r.Member.Name}{(r.Result.Detail[l].StartsWith(label[l], StringComparison.Ordinal) ? r.Result.Detail[l][label[l].Length..] : " : " + r.Result.Detail[l])}"))
            + l.Pick($" → {successes}/{results.Count} réussites : ", $" → {successes}/{results.Count} successes: ") + (success ? l.Pick("RÉUSSITE", "SUCCESS") : l.Pick("ÉCHEC", "FAILURE")) + ".");
        var report = LocalizedText.Create(l => l.Pick("Test de groupe — ", "Group check — ") + label[l] + l.Pick($" DD {spec.Dc}", $" DC {spec.Dc}") + (reason is null ? "" : $" ({reason})")
            + l.Pick($" : {successes} sur {results.Count} réussissent ({string.Join(", ", results.Select(r => $"{r.Member.Name} {(r.Result.Success == true ? "réussit" : "échoue")}"))}) → ",
                $": {successes} of {results.Count} succeed ({string.Join(", ", results.Select(r => $"{r.Member.Name} {(r.Result.Success == true ? "succeeds" : "fails")}"))}) → ")
            + (success ? l.Pick("RÉUSSITE DU GROUPE", "THE PARTY SUCCEEDS") : l.Pick("ÉCHEC DU GROUPE", "THE PARTY FAILS")));
        return new GmRollResolution(detail, report, success);
    }

    private GmRollResolution Roll(GmAction action, IRandomSource random, bool mayHold, bool group = true)
    {
        if (action.Type == Resurrect && Validate(action) is null)
            return ResolveResurrect(action, random);
        if (action.Type is not (RequestCheck or RequestSave or Rest or CastSpell or UseItem or UseAbility or Hazard or Heal) || Validate(action) is not null)
            throw new ArgumentException($"Not a valid roll request: {action.Arguments.GetRawText()}.", nameof(action));

        if (group && action.Type == RequestCheck && IsGroupCheck(action))
            return GroupCheck(action, random);

        if (action.Type == CastSpell)
            return CastWithRoll(action, random);

        if (action.Type == UseItem)
            return UseItemWithRoll(action, random);

        if (action.Type == UseAbility)
            return UseAbilityWithRoll(action, random);

        if (action.Type == Hazard)
            return RollHazard(action, random);

        if (action.Type == Heal)
            return RollHeal(action, random);

        if (action.Type == Rest)
        {
            var rest = Rests.ShortRest(Stats(), random);
            Sheet = rest.Sheet;
            var text = Join(RestText(RestKind.Short, rest), Group.Rest(RestKind.Short, random));
            return new GmRollResolution(text, text, null) { Elapsed = ShortRestMinutes };
        }

        // A failed roll held for the player's choice: kept as it was, or rerolled with Heroic Inspiration.
        LocalizedText? first = null;
        if (Sheet.HeldRoll is { } held && held.Action == HeldKey(action))
        {
            Sheet = Sheet with { HeldRoll = null };
            if (held.Reroll != true || !Sheet.HeroicInspiration)
                return new GmRollResolution(new(held.DetailFr, held.DetailEn), new(held.ReportFr, held.ReportEn), false);
            Sheet = Sheet with { HeroicInspiration = false };
            first = new(held.DetailFr, held.DetailEn);
        }
        var (spec, label) = BuildSpec(action);
        var setup = BuildTest(spec);
        AddSightPenalty(setup);
        // Guidance: +1d4 to the next ability check, then it ends. Bless: +1d4 to saving throws while it lasts.
        if (action.Type == RequestCheck && Sheet.ActiveSpells.Contains("guidance"))
        {
            setup.AddModifier(new("Assistance", "Guidance"), random.NextInt(1, 4));
            Sheet = Spellcasting.EndEffect(Sheet, "guidance");
        }
        if (action.Type == RequestSave)
            AddSaveEffects(setup, spec, random);
        var result = D20TestResolver.Resolve(setup, random);
        var tacticalMind = first is null ? TacticalMind(action, ref result, random) : null;
        // Asked at each failure: the failed roll waits for the player's choice instead of being rerolled at once.
        bool ask = mayHold && first is null && Sheet.AskInspiration && !Sheet.KeepInspiration && Sheet.HeroicInspiration && result.Success == false && !result.AutoFailed;
        var inspired = first is not null || ask ? null : Inspire(ref result, random);
        if (!ask)
        {
            var sheet = Sheet;
            if (BardicDice.Boost(ref sheet, ref result, random) is { } bardic)
            {
                Sheet = sheet;
                inspired = inspired is null ? bardic : LocalizedText.Create(l => inspired[l] + bardic[l]);
            }
            var luckSheet = Sheet;
            if (DarkOnesOwnLuck.Boost(Stats(), ref luckSheet, ref result, random) is { } luck)
            {
                Sheet = luckSheet;
                inspired = inspired is null ? luck : LocalizedText.Create(l => inspired[l] + luck[l]);
            }
            var peerlessSheet = Sheet;
            if (PeerlessSkill.Boost(Stats(), ref peerlessSheet, ref result, random) is { } peerless)
            {
                Sheet = peerlessSheet;
                inspired = inspired is null ? peerless : LocalizedText.Create(l => inspired[l] + peerless[l]);
            }
            // Boon of Fate, Improve Fate (the game's rule: see Definitions.BoonOfFateGrant).
            var fateSheet = Sheet;
            if (EpicBoons.BoostFate(Stats(), ref fateSheet, ref result, random) is { } fate)
            {
                Sheet = fateSheet;
                inspired = inspired is null ? fate : LocalizedText.Create(l => inspired[l] + fate[l]);
            }
        }
        var reason = action.GetText("reason");
        var detail = D20TestText.Describe(result, label);
        if (tacticalMind is not null)
            detail = LocalizedText.Create(l => detail[l] + tacticalMind[l]);
        if (inspired is not null)
            detail = LocalizedText.Create(l => detail[l] + inspired[l]);
        if (first is not null)
            detail = LocalizedText.Create(l => detail[l] + l.Pick($" (Inspiration héroïque dépensée, premier jet : {first[l]})", $" (Heroic Inspiration expended, first roll: {first[l]})"));
        var report = LocalizedText.Create(l =>
            label[l] + l.Pick($" DD {spec.Dc}", $" DC {spec.Dc}") + (reason is null ? "" : $" ({reason})")
            + l.Pick($" : total {result.Total}", $": total {result.Total}") + D20TestText.Outcome(result)[l].ToUpper(l.Culture()));
        if (ask)
        {
            Sheet = Sheet with { HeldRoll = new HeldRoll(HeldKey(action), detail.French, detail.English, report.French, report.English) };
            return new GmRollResolution(LocalizedText.Create(l => detail[l] + l.Pick(" — relancer avec l’Inspiration héroïque ? (choix en attente, puis confirmez le jet)",
                " — reroll with Heroic Inspiration? (choice pending, then confirm the roll)")), report, false) { Held = true };
        }
        return new GmRollResolution(detail, report, result.Success);
    }

    /// <summary>Lasting effects on a saving throw: Bless (+1d4), Antitoxin (Advantage against Poisoned).</summary>
    private void AddSaveEffects(D20TestSetup setup, D20TestSpec spec, IRandomSource random)
    {
        AddOutOfFightAura(setup, spec);
        if (Sheet.ActiveSpells.Contains("bless"))
            setup.AddModifier(new("Bénédiction", "Bless"), random.NextInt(1, 4));
        if (spec.Against == Condition.Poisoned && Consumables.HasEffect(Sheet, Consumables.AntitoxinEffect))
            setup.AddAdvantage(new("Antidote", "Antitoxin"), RollMode.Advantage);
    }

    /// <summary>
    /// Fighter's Tactical Mind on a failed ability check: when 1d10 could turn it into a success and a Second Wind use is
    /// left, the engine rolls it (the use is expended only if the check then succeeds, so trying costs nothing). Returns the
    /// line to append to the roll's detail, or null.
    /// </summary>
    private LocalizedText? TacticalMind(GmAction action, ref D20TestResult result, IRandomSource random)
    {
        var stats = Stats();
        if (action.Type != RequestCheck || result.Success != false || result.AutoFailed || result.Spec.Dc is not { } dc || dc - result.Total > 10
            || stats.TacticalMindSource is not { } source || stats.SecondWind is not { } secondWind || stats.RemainingUses(secondWind) == 0)
            return null;
        int d10 = random.NextInt(1, 10);
        result.Setup.AddModifier(source, d10);
        result = result with { Total = result.Total + d10 };
        bool success = result.Total >= dc;
        if (success)
            Sheet = Sheet.WithExpendedUse(secondWind.Id);
        return LocalizedText.Create(l => l.Pick($" ({source[l]} : 1d10 [{d10}], ", $" ({source[l]}: 1d10 [{d10}], ")
            + (success ? l.Pick($"{secondWind.Name[l]} dépensé)", $"{secondWind.Name[l]} expended)") : l.Pick($"{secondWind.Name[l]} conservé)", $"{secondWind.Name[l]} kept)")));
    }

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random)
    {
        if (actions.Count == 0 || actions.Any(a => a.Type != StartCombat || Validate(a) is not null))
            throw new ArgumentException("Encounters start from valid start_combat actions.", nameof(actions));
        // One fight: the first group that names a surprise sets it for the whole fight.
        var surprise = actions.Select(SurpriseOf).FirstOrDefault(s => s != FightSurprise.None);
        return new Srd521Encounter(this, Fight.Start(catalog, Sheet, actions.Select(EnemyGroup).ToList(), random, surprise, Ambient, companions: Group.FightCompanions,
            cover: CoverOf(actions), allies: Group.FightAllies, sunlight: Sunlit, underwater: UnderwaterOf(actions), lair: LairOf(actions)));
    }

    /// <summary>
    /// Just after a lost fight: when the GM's new fight is against a creature among the <paramref name="survivors"/>, it is the
    /// same fight going on — the survivors come back with their wounds (and names), and the GM's groups of those creatures
    /// are dropped (other creatures join them).
    /// </summary>
    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors)
    {
        var standing = survivors?.Deserialize<List<EnemyGroup>>(CharacterSheetJson.Options) ?? [];
        var groups = actions.Select(EnemyGroup).ToList();
        if (standing.Count == 0 || !groups.Any(g => standing.Any(s => s.MonsterId == g.MonsterId)))
            return StartEncounter(actions, random);
        if (actions.Any(a => a.Type != StartCombat || Validate(a) is not null))
            throw new ArgumentException("Encounters start from valid start_combat actions.", nameof(actions));
        var resumed = standing.Select(s => s with { Range = groups.FirstOrDefault(g => g.MonsterId == s.MonsterId)?.Range ?? s.Range })
            .Concat(groups.Where(g => standing.All(s => s.MonsterId != g.MonsterId))).ToList();
        var intro = LocalizedText.Create(l => l.Pick("Le combat reprend contre les survivants : ", "The fight resumes against the survivors: ")
            + string.Join(", ", standing.Select(s => $"{s.Name ?? catalog.Monsters[s.MonsterId].Name[l]} ({s.HitPoints}/{catalog.Monsters[s.MonsterId].HitPoints} {l.Pick("PV", "HP")})")) + ".");
        var surprise = actions.Select(SurpriseOf).FirstOrDefault(s => s != FightSurprise.None);
        return new Srd521Encounter(this, Fight.Start(catalog, Sheet, resumed, random, surprise, Ambient, intro, Group.FightCompanions, CoverOf(actions), Group.FightAllies, Sunlit, UnderwaterOf(actions), LairOf(actions)));
    }

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        new Srd521Encounter(this, Fight.Restore(catalog, Srd521Encounter.Load(state), random));

    /// <summary>The group of a start_combat action; "name" (an NPC, given by the engine for a planned fight) names a single foe.</summary>
    private EnemyGroup EnemyGroup(GmAction action)
    {
        var name = action.GetText("name") is { Length: > 0 } named ? named : null;
        return new(
            Encounters.FindMonster(catalog, action.GetText("monster")!)!.Id,
            name is null ? Adjusted(action.GetInt("count")!.Value, Difficulty) : action.GetInt("count")!.Value,
            ParseDistance(action.GetString("distance"))!.Value,
            name);
    }

    /// <summary>The difficulty of fights the game's options ask (<see cref="global::Rpg.Game.GameOptions.Difficulty"/>), set by the party.</summary>
    public global::Rpg.Game.GameDifficulty Difficulty { get; set; }

    /// <summary>
    /// The game's rule for the difficulty option: a group of unnamed foes has a third fewer creatures when easier (at least one;
    /// a lone foe stays), half again as many when harder (at least one more). A named foe stays alone.
    /// </summary>
    public static int Adjusted(int count, global::Rpg.Game.GameDifficulty difficulty) => difficulty switch
    {
        global::Rpg.Game.GameDifficulty.Easier => Math.Max(1, count - count / 3),
        global::Rpg.Game.GameDifficulty.Harder => count + Math.Max(1, count / 2),
        _ => count,
    };

    /// <summary>The cover of a fight: the best one its start_combat actions name; missing (planned fights, older scripts) = none.</summary>
    private static FightCover CoverOf(IReadOnlyList<GmAction> actions) =>
        actions.Select(a => ParseCover(a.GetString("cover")) ?? FightCover.None).DefaultIfEmpty(FightCover.None).Max();

    /// <summary>Whether a fight is underwater: one of its start_combat actions says so; missing = out of the water.</summary>
    private static bool UnderwaterOf(IReadOnlyList<GmAction> actions) => actions.Any(a => ParseWater(a.GetString("underwater")) == true);

    /// <summary>Whether a fight happens in a legendary monster's lair: one of its start_combat actions says so; missing = outside it.</summary>
    private static bool LairOf(IReadOnlyList<GmAction> actions) => actions.Any(a => ParseLair(a.GetString("lair")) == true);

    private static bool? ParseWater(string? text) =>
        text is null ? null
        : Srd521GameRules.Waters.Where(w => SameName(text, w.Label.French) || SameName(text, w.Label.English)).Select(w => (bool?)w.Underwater).FirstOrDefault();

    private static bool? ParseLair(string? text) =>
        text is null ? null
        : Srd521GameRules.Lairs.Where(l => SameName(text, l.Label.French) || SameName(text, l.Label.English)).Select(l => (bool?)l.Lair).FirstOrDefault();

    private static FightCover? ParseCover(string? text) =>
        text is null ? null
        : Srd521GameRules.Covers.Where(c => SameName(text, c.Label.French) || SameName(text, c.Label.English)).Select(c => (FightCover?)c.Cover).FirstOrDefault();

    /// <summary>
    /// heroic_inspiration: the character gains Heroic Inspiration; one who already has it gives it to a party member who lacks
    /// it (SRD), else nothing changes.
    /// </summary>
    private GmActionApplied GrantHeroicInspiration()
    {
        if (!Sheet.HeroicInspiration)
        {
            Sheet = Sheet with { HeroicInspiration = true };
            return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{Sheet.Name} reçoit l'Inspiration héroïque.", $"{Sheet.Name} gains Heroic Inspiration.")));
        }
        if (PartyMembers.FirstOrDefault(p => p != this && !p.Sheet.HeroicInspiration) is { } other)
        {
            other.Sheet = other.Sheet with { HeroicInspiration = true };
            return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                $"{Sheet.Name} a déjà l'Inspiration héroïque : il la donne à {other.Sheet.Name}.", $"{Sheet.Name} already has Heroic Inspiration: they give it to {other.Sheet.Name}.")));
        }
        return new GmActionApplied(LocalizedText.Empty);
    }

    /// <summary>
    /// Heroic Inspiration on a failed ability check or saving throw outside a fight: expended to reroll it, the new roll is kept.
    /// Returns the line to append to the roll's detail, or null.
    /// </summary>
    /// <summary>What identifies the action of a held roll: its type and arguments.</summary>
    private static string HeldKey(GmAction action) => action.Type + " " + action.Arguments.GetRawText();

    private LocalizedText? Inspire(ref D20TestResult result, IRandomSource random)
    {
        if (result.Success != false || result.AutoFailed || !Sheet.HeroicInspiration || Sheet.KeepInspiration)
            return null;
        Sheet = Sheet with { HeroicInspiration = false };
        var first = D20TestText.Describe(result, LocalizedText.Empty);
        result = D20TestResolver.Resolve(result.Setup, random);
        return LocalizedText.Create(l => l.Pick($" (Inspiration héroïque dépensée : premier jet {first[l].Trim()}, relancé)", $" (Heroic Inspiration expended: first roll {first[l].Trim()}, rerolled)"));
    }

    /// <summary>The "surprise" of a start_combat action; missing (older scripts) = none.</summary>
    private static FightSurprise SurpriseOf(GmAction action) => ParseSurprise(action.GetString("surprise")) ?? FightSurprise.None;

    private static FightSurprise? ParseSurprise(string? text) =>
        text is null ? null
        : Srd521GameRules.Surprises.Where(s => SameName(text, s.Label.French) || SameName(text, s.Label.English)).Select(s => (FightSurprise?)s.Surprise).FirstOrDefault();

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
            TryParseTest(action.GetString("test"), out var skill, out var ability, out var tool);
            if (tool is not null)
                return (D20TestSpec.Check(ability, dc) with { Situational = mode, Tool = tool.Id, ToolSkills = tool.Skills }, LocalizedText.Create(l => l.Pick(
                    $"Test {RulesText.OfAbility(ability)} ({tool.Name[l]})",
                    $"{RulesText.Name(ability)[l]} ({tool.Name[l]}) check")));
            if (skill is { } s)
            {
                var a = Skills.AbilityOf(s);
                return (D20TestSpec.Check(s, dc) with { Situational = mode }, LocalizedText.Create(l => l.Pick(
                    $"Test {RulesText.OfAbility(a)} ({RulesText.Name(s)[l]})",
                    $"{RulesText.Name(a)[l]} ({RulesText.Name(s)[l]}) check")));
            }
            return (D20TestSpec.Check(ability, dc) with { Situational = mode }, LocalizedText.Create(l => l.Pick(
                $"Test {RulesText.OfAbility(ability)}",
                $"{RulesText.Name(ability)[l]} check")));
        }

        RulesText.TryParseAbility(action.GetString("ability"), out var saveAbility);
        TryParseAgainst(action.GetString("against"), out var against);
        return (D20TestSpec.Save(saveAbility, dc) with { Situational = mode, Against = against }, LocalizedText.Create(l => l.Pick(
            $"Jet de sauvegarde {RulesText.OfAbility(saveAbility)}",
            $"{RulesText.Name(saveAbility)[l]} saving throw")));
    }

    /// <summary>Word starts (normalized) betraying an attack resolved as a check, which small models tend to do.</summary>
    private static readonly string[] AttackWords = ["attaqu", "attack", "frapp", "poignard", "assomm", "tirersur", "strike", "stab", "shootat", "combat", "fight"];

    /// <summary>Word starts naming whoever fights, not an attack.</summary>
    private static readonly string[] FighterWords = ["combattant", "fighter"];

    /// <summary>Rejects checks and saves whose reason is an attack: fights are played by the engine (start_combat).</summary>
    private static LocalizedText? IsAttack(GmAction action)
    {
        // At the start of a word or of two words joined ("tirer sur"), and not a name for whoever fights: "passing the
        // sleeping ogre under the eyes of the goblin fighter (combattant)" is a Stealth check (Claude Haiku, 2026-11-21).
        var words = System.Text.RegularExpressions.Regex.Split(action.GetString("reason") ?? "", @"[^\p{L}\p{N}]+")
            .Select(RulesText.Normalize).Where(w => w.Length > 0).ToList();
        var candidates = words.Concat(words.Zip(words.Skip(1), (a, b) => a + b))
            .Where(w => !FighterWords.Any(w.StartsWith));
        return candidates.Any(w => AttackWords.Any(w.StartsWith))
            ? new("Une attaque ne se résout pas par un test ni une sauvegarde : lance le combat avec start_combat (le moteur joue les attaques).",
                "An attack is not resolved by a check or a save: start the fight with start_combat (the engine plays the attacks).")
            : null;
    }

    /// <summary>A planned roll of an adventure (request_check or request_save), checked without a character.</summary>
    internal static LocalizedText? ValidatePlannedRoll(GmAction action) => action.Type switch
    {
        RequestCheck => !TryParseTest(action.GetString("test"), out _, out _, out _) ? Invalid("test", action.GetString("test")) : ValidateRoll(action),
        RequestSave => !RulesText.TryParseAbility(action.GetString("ability"), out _) ? Invalid("ability", action.GetString("ability"))
            : !TryParseAgainst(action.GetString("against"), out _) ? Invalid("against", action.GetString("against"))
            : ValidateRoll(action),
        Hazard => ValidateHazardParameters(action),
        _ => new($"Un jet prévu est request_check, request_save ou hazard, pas {action.Type}.", $"A planned roll is request_check, request_save or hazard, not {action.Type}."),
    };

    /// <summary>Error in an action granted by an adventure's planned reward: XP, money or an item, with valid values.</summary>
    internal static LocalizedText? ValidatePlannedReward(GmAction action) => action.Type switch
    {
        AwardXp => action.GetInt("amount") is not (>= 1 and <= 10000) ? Invalid("amount", action.GetInt("amount")?.ToString()) : null,
        GiveMoney => ParseMoney(action) is null ? Invalid("amount/currency", $"{action.GetInt("amount")} {action.GetString("currency")}") : null,
        GiveItem => action.GetText("item") is null || action.GetInt("quantity") is not (>= 1 and <= 100)
            ? Invalid("item/quantity", $"{action.GetString("item")} × {action.GetInt("quantity")}") : null,
        _ => new($"Une récompense prévue est award_xp, give_money ou give_item, pas {action.Type}.", $"A planned reward is award_xp, give_money or give_item, not {action.Type}."),
    };

    private static LocalizedText? ValidateRoll(GmAction action)
    {
        if (action.GetInt("dc") is not (>= 1 and <= 40))
            return Invalid("dc", action.GetInt("dc")?.ToString());
        return ParseMode(action.GetString("mode")) is null ? Invalid("mode", action.GetString("mode")) : null;
    }

    /// <param name="tool">A tool of the catalog named by <paramref name="text"/> (its ability in <paramref name="ability"/>).</param>
    private static bool TryParseTest(string? text, out Skill? skill, out Ability ability, out ToolDefinition? tool)
    {
        skill = null;
        ability = default;
        tool = null;
        if (text is not null && Srd521GameRules.Instance.Tools.FirstOrDefault(t => t.Id == text || SameName(text, t.Name.French) || SameName(text, t.Name.English)) is { } named)
        {
            tool = named;
            ability = named.Ability!.Value;
            return true;
        }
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

    internal static Money? ParseMoney(GmAction action)
    {
        if (action.GetInt("amount") is not (>= 1 and var amount) || action.GetString("currency") is not { } currency)
            return null;
        return Currencies.Where(c => SameName(currency, c.Unit) || SameName(currency, c.Label.French) || SameName(currency, c.Label.English))
            .Select(c => (Money?)c.Create(amount))
            .FirstOrDefault();
    }

    /// <summary>Catalog item by id, name or alias in either language (case, accents and spacing ignored).</summary>
    private ItemDefinition? FindCatalogItem(string name) => Consumables.FindInCatalog(catalog, name);

    private int OwnedQuantity(string name)
    {
        if (Ammunition.Of(FindCatalogItem(name)) is { } ammunition)
            return Ammunition.Left(Sheet, ammunition);
        if (FindCatalogItem(name) is { } item)
            return Sheet.Inventory.Where(e => e.ItemId == item.Id).Sum(e => e.Quantity);
        return Sheet.StoryItems.Where(i => SameName(i.Name, name)).Sum(i => i.Quantity);
    }

    private string OwnedItems(Language l)
    {
        var items = Sheet.Inventory.Select(e => ItemLabel(e, l))
            .Concat(Sheet.StoryItems.Select(i => Quantity(i.Name, i.Quantity) + (i.Equipped ? l.Pick(" (équipé)", " (equipped)") : ""))).ToList();
        return items.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", items);
    }

    public IReadOnlyList<LocalizedText> CarriedItems =>
        [.. Sheet.Inventory.Select(e => catalog.Items.TryGetValue(e.ItemId, out var item) ? item.Name : LocalizedText.Invariant(e.ItemId)).Distinct(),
            .. Sheet.StoryItems.Select(i => LocalizedText.Invariant(i.Name))];

    public LocalizedText? CanRelease(string item, int quantity) => Validate(GmAction.Create(TakeItem, new { item, quantity }));

    public LocalizedText Release(string item, int quantity) => Remove(item, quantity);

    public LocalizedText Receive(string item, int quantity)
    {
        Apply(GmAction.Create(GiveItem, new { item, quantity }));
        if (Ammunition.Of(FindCatalogItem(item)) is { } ammunition && Ammunition.PiecesNamed(ammunition, item, quantity) == quantity)
            return Ammunition.PieceName(ammunition);
        return FindCatalogItem(item)?.Name ?? LocalizedText.Invariant(item);
    }

    /// <summary>Removes items (unequipped stacks first) and returns the item's name.</summary>
    private LocalizedText Remove(string name, int quantity)
    {
        if (Ammunition.Of(FindCatalogItem(name)) is { } ammunition)
        {
            // Named by the bundle ("Flèches (20)"), the quantity counts bundles; else pieces: the name returned keeps that unit.
            int pieces = Ammunition.PiecesNamed(ammunition, name, quantity);
            Sheet = Ammunition.AddPieces(Sheet, ammunition, -pieces);
            return pieces == quantity ? Ammunition.PieceName(ammunition) : ammunition.Name;
        }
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

    /// <summary>
    /// Names that are experience or money, not an item: give_item "XP" ×25 handed to a companion besides award_xp
    /// (Gemma 4 12B, 2026-12-04) put an item "XP" in their inventory. Only the bare name is refused ("Gold Ring" is an item).
    /// </summary>
    private static readonly HashSet<string> ExperienceNames =
        ["xp", "px", "exp", "experience", "experiencepoint", "experiencepoints", "pointdexperience", "pointsdexperience", "pointsexperience"];

    private static readonly HashSet<string> MoneyNames =
    [
        "gp", "po", "gold", "goldpiece", "goldpieces", "goldcoin", "goldcoins", "piecedor", "piecesdor", "or",
        "sp", "pa", "silver", "silverpiece", "silverpieces", "silvercoin", "silvercoins", "piecedargent", "piecesdargent",
        "cp", "pc", "copper", "copperpiece", "copperpieces", "coppercoin", "coppercoins", "piecedecuivre", "piecesdecuivre",
        "pp", "platinum", "platinumpiece", "platinumpieces", "piecedeplatine", "piecesdeplatine",
        "ep", "pe", "electrum", "electrumpiece", "electrumpieces", "piecedelectrum", "piecesdelectrum",
        "coin", "coins", "money", "piece", "pieces", "argent",
    ];

    private static LocalizedText? NotAnItem(string name)
    {
        var key = new string(RulesText.Normalize(name).Where(char.IsLetter).ToArray());
        if (ExperienceNames.Contains(key))
            return new($"« {name} » est de l'expérience, pas un objet : utilise award_xp (le moteur partage l'XP avec les compagnons), ou retire cette action si l'XP est déjà accordée.",
                $"\"{name}\" is experience, not an item: use award_xp (the engine shares XP with the companions), or remove this action if the XP is already granted.");
        return MoneyNames.Contains(key)
            ? new($"« {name} » est de l'argent, pas un objet : utilise give_money (montant et monnaie).",
                $"\"{name}\" is money, not an item: use give_money (amount and currency).")
            : null;
    }

    private static LocalizedText Missing(string parameter) =>
        new($"Paramètre « {parameter} » manquant ou vide.", $"Parameter \"{parameter}\" is missing or empty.");

    private static LocalizedText Invalid(string parameter, string? value) =>
        new($"Valeur invalide pour « {parameter} » : « {value} ».", $"Invalid value for \"{parameter}\": \"{value}\".");
}
