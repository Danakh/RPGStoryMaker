using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// The class and species abilities of levels 1 to 5 that mostly live in fights (Action Surge, Rage, Wild Shape, Monk's Focus,
/// Breath Weapon…). Their rules are written against <see cref="IRulesContext"/>; what only a fight has (the turn's economy,
/// the combatant's states, enemies, attacks) comes through <see cref="IRulesContext.Turn"/>. Those aimed at an enemy only
/// (<see cref="AbilityDefinition.EnemyOnly"/>: Flurry of Blows, Land's Aid…) have their buttons in each enemy's group.
/// </summary>
internal static class FightAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    private static bool Has(string[] words, params string[] any) => words.Select(RulesText.Normalize).Any(any.Contains);

    private static readonly string[] Reverting = ["humaine", "reprendre", "fin", "revert", "end"];

    private static LocalizedText? HeavyArmor(IRulesContext context) => context.Stats.EquippedArmor?.Category == Definitions.ArmorCategory.Heavy
        ? T("Impossible d’entrer en Rage en armure lourde.", "Cannot rage in Heavy armor.") : null;

    /// <summary>The Undead enemies within 30 feet not turned yet.</summary>
    private static List<AbilityTarget> Turnable(IRulesContext context) =>
        [.. context.Enemies.Where(e => e.Feet <= 30 && context.Turn!.Find(e) is { TurnedUntilRound: 0 } c && c.Monster?.IsOfType("Undead") == true)];

    private static IReadOnlyList<(string Id, LocalizedText Name, int Cost)> CunningEffects(Characters.CharacterStats stats) =>
        stats.DeviousStrikesSource is null ? Fight.CunningStrikeEffects : [.. Fight.CunningStrikeEffects, .. Fight.DeviousStrikeEffects];

    /// <summary>The Beast form a use of Wild Shape names (its id, or its name in either language); null when the character does not know it.</summary>
    private static Definitions.MonsterDefinition? Beast(IRulesContext context, AbilityUse use)
    {
        var catalog = Content.ContentLoader.LoadSrd();
        var key = RulesText.Normalize(use.Option ?? "");
        return context.Stats.WildShapeForms.Select(id => catalog.Monsters[id])
            .FirstOrDefault(m => m.Id == use.Option || RulesText.Normalize(m.Name.French) == key || RulesText.Normalize(m.Name.English) == key);
    }

    private static Definitions.AreaOfEffect BreathArea(string? shape) => shape == "line" ? new(Rpg.Tactics.AreaShape.Line, 30) : new(Rpg.Tactics.AreaShape.Cone, 15);

    /// <summary>Whether a breath can be let out: an enemy within its reach, or on a map a square aimed at.</summary>
    private static bool CanBreathe(IRulesContext context, string? shape) => context.Turn!.Caught(BreathArea(shape)) is { } caught ? caught.CanLay : BreathTargets(context, shape).Count > 0;

    /// <summary>Whom a Breath Weapon reaches: on a map, everyone in its area; on zones, a 15-foot Cone, the enemies in melee; a 30-foot Line, the two nearest within 30 feet.</summary>
    private static IReadOnlyList<AbilityTarget> BreathTargets(IRulesContext context, string? shape) =>
        context.Turn!.Caught(BreathArea(shape)) is { } caught ? caught.Targets
        : shape == "line" ? [.. context.Enemies.Where(e => e.Feet <= 30).OrderBy(e => e.Feet).Take(2)]
        : [.. context.Enemies.Where(e => e.Feet <= 5)];

    /// <summary>The living enemy a use aims at (<see cref="AbilityUse.EnemyId"/>); null when none or not an enemy.</summary>
    private static AbilityTarget? Enemy(IRulesContext context, AbilityUse use) => context.Enemies.FirstOrDefault(e => e.Id == use.EnemyId);

    /// <summary>The enemy aimed at, or the weakest in melee.</summary>
    private static AbilityTarget? MeleeTarget(IRulesContext context, AbilityUse use) =>
        use.EnemyId is null ? context.Enemies.Where(e => e.Feet <= 5).OrderBy(e => e.HitPoints).FirstOrDefault() : Enemy(context, use);

    private static AttackOption Unarmed(IRulesContext context) => context.Turn!.Attacks.First(o => o.Id == AttackOptions.UnarmedStrikeId);

    /// <summary>Martial Arts' strikes: an enemy in melee the Unarmed Strike can reach.</summary>
    private static LocalizedText? CannotStrikeUnarmed(IRulesContext context, AbilityUse use) =>
        MeleeTarget(context, use) is not { } target ? T("Aucun adversaire au contact.", "No enemy in melee.") : context.Turn!.CheckAttack(Unarmed(context), target);

    /// <summary>Land's Aid's Sphere: the enemy aimed at, or the nearest.</summary>
    private static AbilityTarget? LandsAidTarget(IRulesContext context, AbilityUse use) =>
        use.EnemyId is null ? context.Enemies.OrderBy(e => e.Feet).FirstOrDefault() : Enemy(context, use);

    /// <summary>The Vampiric Touch the actor keeps in effect, if any.</summary>
    private static Characters.CharacterSpell? VampiricTouchSpell(IRulesContext context) =>
        context.Stats.Spells.FirstOrDefault(s => s.Spell.Effect is Definitions.SpellAttackEffect { Rider: "vampiricTouch" } && context.Sheet.ActiveSpells.Contains(s.Spell.Id));

    /// <summary>The enemy aimed at, or the weakest in melee within reach (not a ghost inside a body).</summary>
    private static AbilityTarget? VampiricTarget(IRulesContext context, AbilityUse use) =>
        use.EnemyId is null ? context.Enemies.Where(e => e.Feet <= 5 && !context.Turn!.Absent(context.Turn.Find(e))).OrderBy(e => e.HitPoints).FirstOrDefault() : Enemy(context, use);

    /// <summary>
    /// The Spiritual Weapon (or a spell like it) the actor keeps in play: a spell they know, or one cast from a scroll (then
    /// attacking with their ability for that list, Charisma by default).
    /// </summary>
    private static Characters.CharacterSpell? SpiritualWeaponSpell(IRulesContext context)
    {
        var stats = context.Stats;
        if (stats.Spells.FirstOrDefault(s => s.Spell.Effect is Definitions.SpellAttackEffect { Rider: "spiritualWeapon" } && context.Sheet.ActiveSpells.Contains(s.Spell.Id)) is { } known)
            return known;
        var catalog = Content.ContentLoader.LoadSrd();
        return context.Sheet.ActiveSpells.Select(id => catalog.Spells.GetValueOrDefault(id)).FirstOrDefault(sp => sp?.Effect is Definitions.SpellAttackEffect { Rider: "spiritualWeapon" }) is { } spell
            ? new Characters.CharacterSpell(spell, spell.Lists.Where(stats.SpellcastingAbilities.ContainsKey).Select(l => (Abilities.Ability?)stats.SpellcastingAbilities[l]).FirstOrDefault() ?? Abilities.Ability.Charisma,
                T("Parchemin de sort", "Spell Scroll"))
            : null;
    }

    private static int InnateSorceryUses(Characters.CharacterStats stats) => stats.InnateSorcery is { } feature ? stats.RemainingUses(feature) : 0;

    private static int SorceryPoints(Characters.CharacterStats stats) => stats.SorceryPoints is { } points ? stats.RemainingUses(points) : 0;

    /// <summary>Patient Defense and Step of the Wind: the Monk's Focus, and 1 Focus Point for the "focus" option.</summary>
    private static LocalizedText? CannotMonkMove(IRulesContext context, AbilityUse use) =>
        context.Stats.Focus is not { } focus ? T("Aptitude Credo du Moine absente.", "No Monk’s Focus feature.")
        : use.Option == "focus" && context.Stats.RemainingUses(focus) == 0 ? T("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).")
        : null;

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "action-surge",
            Name = T("Fougue", "Action Surge"),
            Scope = AbilityScope.Fight,
            Command = "action surge",
            Aliases = ["fougue", "actionsurge", "surge"],
            Feature = stats => stats.ActionSurge,
            NoUseLeft = T("Fougue déjà utilisée (repos nécessaire).", "Action Surge already used (rest needed)."),
            Tactic = (fight, pc) => fight.Enemies.Any(e => !e.Dead) ? new AbilityUse() : null,
            Summary = T("Une action de plus ce tour-ci (pas l’action Magie)", "One more action this turn (not the Magic action)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Fougue (×{fight.RemainingActionSurges})", $"Action Surge (×{fight.RemainingActionSurges})")),
            // Offered once the turn's action is spent: it gives one more.
            Check = (context, _, _) => context.Turn is not { } turn ? null
                : turn.SurgeUsed ? T("Fougue déjà utilisée ce tour-ci.", "Action Surge already used this turn.")
                : turn is { ActionUsed: true, AttacksLeft: 0 } ? null
                : T("Utilisez d’abord l’action du tour : Fougue en donne une de plus.", "Use the turn’s action first: Action Surge gives one more."),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.GrantAction();
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {feature.Name[l]} : une action de plus ce tour-ci.", $"{context.ActorName[l]} — {feature.Name[l]}: one more action this turn.")));
            },
        },
        new()
        {
            Id = "turn-undead",
            Name = T("Renvoi des morts-vivants", "Turn Undead"),
            Scope = AbilityScope.Fight,
            Command = "turn undead",
            Aliases = ["renvoi", "turnundead"],
            Feature = stats => stats.ChannelDivinityEffects.Contains("turnUndead") ? stats.ChannelDivinity : null,
            NoUseLeft = T("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed)."),
            Cost = AbilityCost.MagicAction,
            Summary = T("Action Magie, Conduit divin : les Morts-vivants à 9 m fuient (JS de Sag)", "Magic action, Channel Divinity: Undead within 30 ft flee (Wis save)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Renvoi des morts-vivants (×{fight.RemainingChannelDivinity})", $"Turn Undead (×{fight.RemainingChannelDivinity})")),
            Check = (context, _, _) => Turnable(context).Count > 0 ? null
                : T("Aucun Mort-vivant à 9 m ou moins (non encore renvoyé).", "No Undead within 30 feet (not turned yet)."),
            // Each Undead within 30 feet makes a Wisdom save or is turned (Frightened and Incapacitated, it flees: Fight.Flee)
            // for 1 minute, until it takes damage.
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                int dc = context.Stats.SpellSaveDc(Abilities.Ability.Wisdom);
                var name = T("Renvoi des morts-vivants", "Turn Undead");
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}, {name[l]}."));
                // Sear Undead: one roll of (Wisdom modifier, minimum 1)d8, Radiant damage to each Undead that fails.
                (int Value, string Text)? sear = null;
                foreach (var undead in Turnable(context))
                {
                    if (context.Save(undead, Abilities.Ability.Wisdom, dc, Conditions.Condition.Frightened, magical: true))
                        continue;
                    context.Inflict(undead, Conditions.Condition.Frightened, name);
                    context.Inflict(undead, Conditions.Condition.Incapacitated, name);
                    var turned = context.Turn!.Find(undead);
                    if (context.Stats.SearUndeadSource is { } searName)
                    {
                        sear ??= context.Turn.Roll($"{Math.Max(1, context.Stats.AbilityModifier(Abilities.Ability.Wisdom))}d8");
                        var searText = sear.Value.Text;
                        // The turn effect is set afterwards: this damage doesn't end it.
                        context.Damage(undead, sear.Value.Value, Definitions.DamageType.Radiant, searName, LocalizedText.Create(l => $"{searName[l]} {searText}"));
                        if (turned.Dead || context.Turn.Over)
                            continue;
                    }
                    turned.TurnedUntilRound = context.Turn.Round + 10;
                }
            },
            // When Bloodied or facing several Undead nearby.
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 0,
            Tactic = (fight, pc) => pc.Bloodied || fight.Enemies.Count(e => !e.Dead && e.TurnedUntilRound == 0 && fight.Distance(pc, e) <= 30
                && e.Monster?.IsOfType("Undead") == true) >= 2 ? new AbilityUse() : null,
        },
        new()
        {
            Id = "wild-shape",
            Name = T("Forme sauvage", "Wild Shape"),
            // Outside fights too: the form lasts its hours and goes on in the next fight.
            Scope = AbilityScope.Both,
            // Its use, or a spell slot with Wild Resurgence (WildShapeUses): no single limited use.
            Cost = AbilityCost.BonusAction,
            Check = (context, use, _) =>
            {
                if (Reverting.Contains(RulesText.Normalize(use.Option ?? "")) && context.Turn is { } turn)
                    return turn.Actor.WildShapeForm is null ? T("Aucune Forme sauvage en cours.", "No Wild Shape form.") : null;
                if (Beast(context, use) is not { } beast)
                {
                    var catalog = Content.ContentLoader.LoadSrd();
                    var forms = context.Stats.WildShapeForms;
                    return LocalizedText.Create(l => l.Pick($"Forme inconnue : « {use.Option} ». Formes connues : {string.Join(", ", forms.Select(id => catalog.Monsters[id].Name[l]))}.",
                        $"Unknown form: \"{use.Option}\". Known forms: {string.Join(", ", forms.Select(id => catalog.Monsters[id].Name[l]))}."));
                }
                return (context.Turn?.Actor.WildShapeForm ?? context.Sheet.WildShapeForm) == beast.Id ? T("Vous avez déjà cette forme.", "You already have this form.")
                    : !WildShapeUses.CanSpend(context.Stats) ? T("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).")
                    : null;
            },
            Run = (context, use, _) =>
            {
                if (context.Turn is { } turn)
                {
                    if (Reverting.Contains(RulesText.Normalize(use.Option ?? "")))
                    {
                        turn.EndWildShape(T("action Bonus", "Bonus Action"));
                        return;
                    }
                    // In a fight: the Beast's Armor Class, Speed and attacks (read through CreatureOf); Temporary Hit Points
                    // equal to the Druid level; no spells.
                    var form = Beast(context, use)!;
                    WildShapeUses.Spend(context);
                    var pc = turn.Actor;
                    int speedBefore = turn.Speed;
                    pc.WildShapeForm = form.Id;
                    pc.MovementLeft = Math.Max(0, pc.MovementLeft + turn.Speed - speedBefore);
                    context.GiveTemporaryHitPoints(Math.Max(1, context.Stats.ClassLevel("druid")));
                    turn.RefreshArmorClass();
                    context.Say(LocalizedText.Create(l => l.Pick(
                        $"{context.ActorName[l]} prend la forme d’un {form.Name[l]} (Forme sauvage) : CA {pc.ArmorClass}, Vitesse {RulesText.Distance(form.Speed, l)}, {pc.TemporaryHitPoints} PV temporaires ; pas de sorts.",
                        $"{context.ActorName[l]} takes the form of a {form.Name[l]} (Wild Shape): AC {pc.ArmorClass}, Speed {RulesText.Distance(form.Speed, l)}, {pc.TemporaryHitPoints} Temporary Hit Points; no spells.")));
                    return;
                }
                // Outside fights: the form lasts its hours and goes on in the next fight (SRD "Wild Shape": hours equal to
                // half the Druid level).
                var beast = Beast(context, use)!;
                int minutes = Math.Max(1, context.Stats.ClassLevel("druid") / 2) * 60;
                WildShapeUses.Spend(context);
                context.Sheet = (context.Sheet with { WildShapeForm = beast.Id })
                    .WithEffect(new Characters.TimedEffect(Characters.TimedEffect.OfAbility("wild-shape"), Characters.EffectEnd.Timer, minutes));
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} prend la forme d’un {beast.Name[l]} (Forme sauvage, {minutes / 60} h) : Vitesse {RulesText.Distance(beast.Speed, l)}, sens et mouvements de la bête ; pas de sorts. « reprendre » met fin à la forme.",
                    $"{context.ActorName[l]} takes the form of a {beast.Name[l]} (Wild Shape, {minutes / 60} h): Speed {RulesText.Distance(beast.Speed, l)}, the beast’s senses and movements; no spells. \"revert\" ends the form.")));
            },
            Command = "wild shape",
            Aliases = ["forme", "formesauvage", "wild", "wildshape", "shape"],
            Owned = stats => stats.WildShape is not null,
            Summary = T("Action Bonus : prend la forme d’une Bête", "Bonus Action: takes the form of a Beast"),
            Options = fight => fight.Stats().WildShapeForms,
            // "forme loup", "forme sauvage loup", "wild shape wolf"; "forme humaine" reverts.
            ParseOption = words => string.Join(' ', words.Where(w => RulesText.Normalize(w) is not ("sauvage" or "shape"))),
            Label = (fight, form) => fight.Catalog.Monsters.TryGetValue(form ?? "", out var beast)
                ? LocalizedText.Create(l => l.Pick($"Forme sauvage : {beast.Name[l]}", $"Wild Shape: {beast.Name[l]}")) : T("Forme sauvage", "Wild Shape"),
            Hint = (fight, form) => fight.Catalog.Monsters.TryGetValue(form ?? "", out var beast)
                ? LocalizedText.Create(l => l.Pick($"Action Bonus : CA {beast.ArmorClass}, Vitesse {RulesText.Distance(beast.Speed, l)}", $"Bonus Action: AC {beast.ArmorClass}, Speed {RulesText.Distance(beast.Speed, l)}"))
                : T("Action Bonus", "Bonus Action"),
        },
        new()
        {
            Id = "leave-wild-shape",
            Name = T("Reprendre sa forme", "Revert to your form"),
            Scope = AbilityScope.Fight,
            Command = "revert",
            Aliases = ["reprendre", "revert"],
            Owned = stats => stats.WildShape is not null,
            Summary = T("Action Bonus", "Bonus Action"),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn!.Actor.WildShapeForm is null ? T("Aucune Forme sauvage en cours.", "No Wild Shape form.") : null,
            Run = (context, _, _) => context.Turn!.EndWildShape(T("action Bonus", "Bonus Action")),
        },
        new()
        {
            Id = "innate-sorcery",
            Name = T("Sorcellerie innée", "Innate Sorcery"),
            Scope = AbilityScope.Fight,
            Command = "innate",
            Aliases = ["innee", "sorcellerieinnee", "innate", "innatesorcery"],
            // Its use, or 2 Sorcery Points with Sorcery Incarnate: no single limited use.
            Owned = stats => stats.InnateSorcery is not null,
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : DD des sorts +1, Avantage aux attaques de sort", "Bonus Action: spell save DC +1, Advantage on spell attacks"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Sorcellerie innée (×{fight.RemainingInnateSorcery})", $"Innate Sorcery (×{fight.RemainingInnateSorcery})")),
            Check = (context, _, _) => context.Turn!.Actor.InnateSorcery ? T("Sorcellerie innée est déjà active.", "Innate Sorcery is already active.")
                : InnateSorceryUses(context.Stats) == 0 && !(context.Stats.SorceryIncarnateSource is not null && SorceryPoints(context.Stats) >= 2)
                    ? T("Plus d’utilisation de Sorcellerie innée (Repos long nécessaire).", "No Innate Sorcery use left (Long Rest needed).")
                : null,
            Run = (context, _, _) =>
            {
                // Sorcery Incarnate: with no use left, 2 Sorcery Points pay for it.
                context.Sheet = InnateSorceryUses(context.Stats) == 0
                    ? context.Sheet.WithExpendedUse(Characters.CharacterStats.SorceryPointsId, 2)
                    : context.Sheet.WithExpendedUse(Characters.CharacterStats.InnateSorceryId);
                context.Turn!.Actor.InnateSorcery = true;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Sorcellerie innée : DD des sorts d’Ensorceleur +1, Avantage à leurs jets d’attaque (1 minute).",
                    $"{context.ActorName[l]} — Innate Sorcery: Sorcerer spell save DC +1, Advantage on their attack rolls (1 minute).")));
            },
        },
        new()
        {
            Id = "dragons-breath",
            Name = T("Souffle du dragon", "Dragon’s Breath"),
            Scope = AbilityScope.Fight,
            Command = "breath",
            Aliases = ["souffle", "breath", "dragonsbreath"],
            // The breath of the spell cast earlier: whoever has it active.
            Owned = _ => true,
            Summary = T("Action Magie : cône de 4,50 m, JS de Dextérité", "Magic action: 15-foot Cone, Dexterity save"),
            Cost = AbilityCost.MagicAction,
            Check = (context, _, _) => !context.Sheet.ActiveSpells.Contains("dragons-breath") ? T("Aucun Souffle du dragon en cours.", "No Dragon’s Breath in effect.")
                : !CanBreathe(context, "cone") ? T("Aucun adversaire dans le cône de 4,50 m.", "No enemy in the 15-foot Cone.")
                : null,
            Area = _ => BreathArea("cone"),
            // A 15-foot Cone (the enemies in melee), Dexterity save, 3d6 of an elemental type (the one the first target resists
            // least), half on a success.
            Run = (context, _, _) =>
            {
                var turn = context.Turn!;
                var known = context.Stats.Spells.First(s => s.Spell.Id == "dragons-breath");
                var spell = known.Spell;
                var targets = BreathTargets(context, "cone");
                // On a map, a breath aimed at a square may catch nobody.
                var type = targets.Count == 0 ? Definitions.DamageType.Fire : turn.BestElement(turn.Find(targets[0]), Definitions.DamageType.Fire);
                var (value, text) = turn.Roll(Definitions.SpellUpcast.AddDice("3d6", spell.Upcast?.Dice, Magic.Spellcasting.ExtraLevels(context.Sheet, spell)));
                int dc = turn.SpellSaveDc(known);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} exhale son Souffle du dragon ({RulesText.Name(type)[l]}).", $"{context.ActorName[l]} exhales their Dragon’s Breath ({RulesText.Name(type)[l]}).")));
                var source = Fight.SpellSource(spell, type);
                foreach (var t in targets)
                {
                    if (turn.Find(t).Dead)
                        continue;
                    bool failed = !context.Save(t, Abilities.Ability.Dexterity, dc, magical: true);
                    int amount = failed ? value : value / 2;
                    if (amount > 0)
                        turn.Damage(t, source, amount, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
                }
            },
        },
        new()
        {
            Id = "patient-defense",
            Name = T("Patience défensive", "Patient Defense"),
            Scope = AbilityScope.Fight,
            Command = "patient",
            Aliases = ["patience", "patiencedefensive", "patient", "patientdefense"],
            Owned = stats => stats.MartialArtsSource is not null,
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : Désengagement", "Bonus Action: Disengage"),
            Options = _ => ["", "focus"],
            ParseOption = words => Has(words, "credo", "focus") ? "focus" : "",
            Label = (_, option) => option == "focus" ? T("Patience défensive (Credo)", "Patient Defense (Focus)") : T("Patience défensive", "Patient Defense"),
            Hint = (_, option) => option == "focus" ? T("1 point de Credo : Désengagement et Esquive", "1 Focus Point: Disengage and Dodge") : T("Action Bonus : Désengagement", "Bonus Action: Disengage"),
            Check = (context, use, _) => CannotMonkMove(context, use),
            Run = (context, use, _) =>
            {
                bool focus = use.Option == "focus";
                var turn = context.Turn!;
                turn.Disengage();
                if (focus)
                {
                    context.Sheet = context.Sheet.WithExpendedUse(Characters.CharacterStats.FocusId);
                    turn.Dodge();
                    // Heightened Focus: Temporary Hit Points equal to two rolls of the Martial Arts die.
                    if (context.Stats.HeightenedFocusSource is { } heightened)
                    {
                        var die = context.Stats.MartialArtsDie ?? "1d6";
                        var (temp, text) = turn.Roll($"{die}+{die}");
                        context.GiveTemporaryHitPoints(temp);
                        context.Say(LocalizedText.Create(l => l.Pick($"  {heightened[l]} : {temp} points de vie temporaires ({text}).", $"  {heightened[l]}: {temp} Temporary Hit Points ({text}).")));
                    }
                }
                context.Say(LocalizedText.Create(l => focus
                    ? l.Pick($"{context.ActorName[l]} — Patience défensive (1 point de Credo) : Désengagement et Esquive.", $"{context.ActorName[l]} — Patient Defense (1 Focus Point): Disengage and Dodge.")
                    : l.Pick($"{context.ActorName[l]} — Patience défensive : Désengagement.", $"{context.ActorName[l]} — Patient Defense: Disengage.")));
            },
        },
        new()
        {
            Id = "step-of-the-wind",
            Name = T("Porté par le vent", "Step of the Wind"),
            Scope = AbilityScope.Fight,
            Command = "step",
            Aliases = ["vent", "porteparlevent", "step", "stepofthewind"],
            Owned = stats => stats.MartialArtsSource is not null,
            Summary = T("Action Bonus : Pointe", "Bonus Action: Dash"),
            Options = _ => ["", "focus"],
            ParseOption = words => Has(words, "credo", "focus") ? "focus" : "",
            Label = (_, option) => option == "focus" ? T("Porté par le vent (Credo)", "Step of the Wind (Focus)") : T("Porté par le vent", "Step of the Wind"),
            Hint = (_, option) => option == "focus" ? T("1 point de Credo : Désengagement et Pointe", "1 Focus Point: Disengage and Dash") : T("Action Bonus : Pointe", "Bonus Action: Dash"),
            Cost = AbilityCost.BonusAction,
            Check = (context, use, _) => CannotMonkMove(context, use),
            Run = (context, use, _) =>
            {
                bool focus = use.Option == "focus";
                context.Turn!.Dash();
                if (focus)
                {
                    context.Sheet = context.Sheet.WithExpendedUse(Characters.CharacterStats.FocusId);
                    context.Turn!.Disengage();
                }
                context.Say(LocalizedText.Create(l => focus
                    ? l.Pick($"{context.ActorName[l]} — Porté par le vent (1 point de Credo) : Désengagement et Pointe.", $"{context.ActorName[l]} — Step of the Wind (1 Focus Point): Disengage and Dash.")
                    : l.Pick($"{context.ActorName[l]} — Porté par le vent : Pointe.", $"{context.ActorName[l]} — Step of the Wind: Dash.")));
            },
        },
        new()
        {
            Id = "stunning-strike",
            Name = T("Frappe étourdissante", "Stunning Strike"),
            Scope = AbilityScope.Fight,
            Command = "stun",
            Aliases = ["etourdir", "etourdissante", "frappeetourdissante", "stun", "stunningstrike"],
            Owned = stats => stats.StunningStrikeSource is not null,
            Summary = T("Au prochain coup qui touche : 1 point de Credo, JS de Constitution ou Étourdi", "On the next hit: 1 Focus Point, Constitution save or Stunned"),
            Check = (context, _, _) => context.Turn!.Actor.StunPending || context.Turn.Actor.StunTurn == context.Turn.Number
                    ? T("Frappe étourdissante est déjà prête ou utilisée à ce tour.", "Stunning Strike is already readied or used this turn.")
                : context.Stats.Focus is not { } focus || context.Stats.RemainingUses(focus) == 0 ? T("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).")
                : null,
            // Readied for the next hit with a Monk weapon or an Unarmed Strike this turn (FightMonk.cs's MonkOnHit spends the point).
            Run = (context, _, _) =>
            {
                context.Turn!.Actor.StunPending = true;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} prépare une Frappe étourdissante (au prochain coup qui touche, 1 point de Credo).",
                    $"{context.ActorName[l]} readies a Stunning Strike (on the next hit, 1 Focus Point).")));
            },
            // While Focus Points remain for Flurry of Blows too.
            TacticPhase = AbilityTacticPhase.Opening,
            Tactic = (fight, pc) => fight.RemainingFocus > 1 && fight.Enemies.Any(e => !e.Dead && fight.InMelee(pc, e)) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "sacred-weapon",
            Name = T("Arme sacrée", "Sacred Weapon"),
            Scope = AbilityScope.Fight,
            Command = "sacred weapon",
            // "arme sacrée" is read by the fight commands themselves: "arme" alone is the Spiritual Weapon.
            Aliases = ["sacred", "sacredweapon"],
            Feature = stats => stats.ChannelDivinityEffects.Contains("sacredWeapon") ? stats.ChannelDivinity : null,
            NoUseLeft = T("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed)."),
            Summary = T("Conduit divin : + Charisme aux attaques au corps à corps", "Channel Divinity: + Charisma to melee attacks"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Arme sacrée (×{fight.RemainingChannelDivinity})", $"Sacred Weapon (×{fight.RemainingChannelDivinity})")),
            // As part of the Attack action: before it, or while its attacks remain.
            Check = (context, _, _) => context.Turn!.Actor.SacredWeapon ? T("Arme sacrée est déjà active.", "Sacred Weapon is already active.")
                : context.Turn is { ActionUsed: true, AttacksLeft: 0 }
                    ? T("Arme sacrée accompagne l’action Attaque : l’action de ce tour est déjà utilisée.", "Sacred Weapon comes with the Attack action: this turn’s action is already used.")
                : null,
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.Actor.SacredWeapon = true;
                int bonus = Math.Max(1, context.Stats.AbilityModifier(Abilities.Ability.Charisma));
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {feature.Name[l]}, Arme sacrée : +{bonus} aux jets d’attaque avec ses armes de corps à corps, qui émettent une Lumière vive (10 minutes).",
                    $"{context.ActorName[l]} — {feature.Name[l]}, Sacred Weapon: +{bonus} to attack rolls with their melee weapons, which shed Bright Light (10 minutes).")));
            },
            TacticPhase = AbilityTacticPhase.Weapon,
            Tactic = (fight, pc) => fight.Enemies.Any(e => !e.Dead && fight.InMelee(pc, e)) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "rage",
            Name = T("Rage", "Rage"),
            // Outside fights too (forcing a door): 10 minutes, Advantage on Strength checks and saves; it goes on in the next fight.
            Scope = AbilityScope.Both,
            Feature = stats => stats.Rage,
            NoUseLeft = T("Plus d’utilisation de Rage (repos nécessaire).", "No Rage use left (rest needed)."),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn is { } turn
                ? turn.Actor.Raging ? T("La Rage est déjà active.", "The Rage is already active.") : HeavyArmor(context)
                : context.Sheet.Raging ? T("Déjà en Rage.", "Already raging.") : HeavyArmor(context),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                if (context.Turn is { } turn)
                {
                    // Resistance, Rage Damage, Advantage on Strength checks and saves; no spells nor Concentration.
                    turn.EndConcentration(feature.Name);
                    turn.Actor.Raging = true;
                    turn.Actor.RageKeptTurn = turn.Number;
                    int bonus = context.Stats.RageDamage;
                    context.Say(LocalizedText.Create(l => l.Pick(
                        $"{context.ActorName[l]} entre en Rage : Résistance aux dégâts contondants, perforants et tranchants, +{bonus} aux dégâts des attaques basées sur la Force, Avantage aux tests et JS de Force.",
                        $"{context.ActorName[l]} enters a Rage: Resistance to Bludgeoning, Piercing and Slashing damage, +{bonus} damage on Strength attacks, Advantage on Strength checks and saves.")));
                    return;
                }
                context.Sheet = (context.Sheet with { Raging = true })
                    .WithEffect(new Characters.TimedEffect(Characters.TimedEffect.OfAbility("rage"), Characters.EffectEnd.Timer, 10));
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} entre en Rage (10 minutes) : Avantage aux tests et jets de sauvegarde de Force ; la Rage continue si un combat éclate.",
                    $"{context.ActorName[l]} enters a Rage (10 minutes): Advantage on Strength checks and saving throws; the Rage goes on if a fight breaks out.")));
            },
            Command = "rage",
            Aliases = ["rage"],
            Summary = T("Action Bonus : Résistance aux dégâts contondants, perforants et tranchants, dégâts de Rage", "Bonus Action: Resistance to Bludgeoning, Piercing and Slashing damage, Rage Damage"),
            Label = (fight, _) => LocalizedText.Create(_ => $"Rage (×{fight.RemainingRages})"),
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 0,
            Tactic = (_, _) => new AbilityUse(),
        },
        new()
        {
            Id = "reckless-attack",
            Name = T("Témérité", "Reckless Attack"),
            Scope = AbilityScope.Fight,
            Command = "reckless",
            Aliases = ["temerite", "reckless", "recklessattack"],
            Owned = stats => stats.RecklessAttackSource is not null,
            Summary = T("Avantage aux attaques de Force jusqu’à votre prochain tour, Avantage aux attaques contre vous", "Advantage on Strength attacks until your next turn, attacks against you have Advantage"),
            Check = (context, _, _) => context.Turn!.Actor.Reckless ? T("Témérité est déjà utilisée à ce tour.", "Reckless Attack is already used this turn.")
                : context.Turn.ActionUsed ? T("Témérité se décide avant le premier jet d’attaque du tour.", "Reckless Attack is decided before the turn’s first attack roll.")
                : null,
            Run = (context, _, _) =>
            {
                context.Turn!.Actor.Reckless = true;
                var source = context.Stats.RecklessAttackSource!;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} : Avantage aux attaques basées sur la Force, mais les attaques contre lui ont l’Avantage jusqu’à son prochain tour.",
                    $"{context.ActorName[l]} — {source[l]}: Advantage on Strength attacks, but attacks against them have Advantage until their next turn.")));
            },
            // While not Bloodied, with an enemy a move away.
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 1,
            Tactic = (fight, pc) => !pc.Bloodied && fight.Enemies.Any(e => !e.Dead && fight.Distance(pc, e) < Fight.Far) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "extend-rage",
            Name = T("Prolonger la Rage", "Extend the Rage"),
            Scope = AbilityScope.Fight,
            Command = "extend",
            Aliases = ["prolonger", "prolongerrage", "extend", "extendrage"],
            Owned = stats => stats.Rage is not null,
            Summary = T("Action Bonus, sans attaquer", "Bonus Action, without attacking"),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn is { Actor.Raging: true } turn && turn.Actor.RageKeptTurn != turn.Number ? null
                : T("Aucune Rage à prolonger à ce tour.", "No Rage to extend this turn."),
            Run = (context, _, _) =>
            {
                context.Turn!.Actor.RageKeptTurn = context.Turn.Number;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} prolonge sa Rage (action Bonus).", $"{context.ActorName[l]} extends their Rage (Bonus Action).")));
            },
        },
        new()
        {
            Id = "cunning-strike",
            Name = T("Frappe malicieuse", "Cunning Strike"),
            Scope = AbilityScope.Fight,
            Command = "strike",
            Aliases = ["frappe", "frappemalicieuse", "malicieuse", "strike", "cunningstrike", "cunning"],
            Owned = stats => stats.CunningStrikeSource is not null,
            Summary = T("Avec la prochaine Attaque sournoise, un ou deux effets (Frappe malicieuse améliorée) pour leur coût en dés", "With the next Sneak Attack, one or two effects (Improved Cunning Strike) for their die cost"),
            Options = fight => [.. Fight.CunningStrikeEffects.Select(e => e.Id), .. fight.Stats().DeviousStrikesSource is not null ? Fight.DeviousStrikeEffects.Select(e => e.Id) : []],
            // "frappe croc-en-jambe", "frappe repli", "strike trip", "strike withdraw", "frappe hebeter", "strike obscure", "frappe assommer".
            ParseOption = words =>
            {
                var effect = string.Concat(words.Select(RulesText.Normalize));
                return effect.Contains("croc", StringComparison.Ordinal) || effect.Contains("trip", StringComparison.Ordinal) ? "trip"
                    : effect.Contains("repli", StringComparison.Ordinal) || effect.Contains("withdraw", StringComparison.Ordinal) ? "withdraw"
                    : effect.Contains("hebet", StringComparison.Ordinal) || effect.Contains("daze", StringComparison.Ordinal) ? "daze"
                    : effect.Contains("aveugl", StringComparison.Ordinal) || effect.Contains("obscure", StringComparison.Ordinal) ? "obscure"
                    : effect.Contains("assomm", StringComparison.Ordinal) || effect.Contains("knockout", StringComparison.Ordinal) ? "knockout"
                    : effect;
            },
            Label = (_, effect) => Fight.CunningStrikeEffects.Concat(Fight.DeviousStrikeEffects).FirstOrDefault(e => e.Id == effect) is { Id: not null } chosen
                ? LocalizedText.Create(l => l.Pick($"Frappe malicieuse : {chosen.Name[l]} ({chosen.Cost}d6)", $"Cunning Strike: {chosen.Name[l]} ({chosen.Cost}d6)")) : T("Frappe malicieuse", "Cunning Strike"),
            Hint = (_, effect) => effect switch
            {
                "trip" => T("Avec la prochaine Attaque sournoise (1d6 de moins) : JS de Dextérité ou À terre", "With the next Sneak Attack (1d6 less): Dexterity save or Prone"),
                "daze" => T("Avec la prochaine Attaque sournoise (2d6 de moins) : JS de Constitution ou hébété à son prochain tour", "With the next Sneak Attack (2d6 less): Constitution save or dazed on its next turn"),
                "obscure" => T("Avec la prochaine Attaque sournoise (3d6 de moins) : JS de Dextérité ou Aveuglé jusqu’à la fin de son prochain tour", "With the next Sneak Attack (3d6 less): Dexterity save or Blinded until the end of its next turn"),
                "knockout" => T("Avec la prochaine Attaque sournoise (6d6 de moins) : JS de Constitution ou Inconscient jusqu’aux dégâts", "With the next Sneak Attack (6d6 less): Constitution save or Unconscious until damaged"),
                _ => T("Avec la prochaine Attaque sournoise (1d6 de moins) : se replier sans attaque d’Opportunité", "With the next Sneak Attack (1d6 less): withdraw without Opportunity Attacks"),
            },
            Check = (context, use, _) =>
            {
                var c = context.Turn!.Actor;
                var effect = use.Option ?? "";
                var options = CunningEffects(context.Stats);
                var chosen = options.FirstOrDefault(e => e.Id == effect);
                if (context.Stats.SneakAttack is not { } sneak)
                    return T("Aptitude Frappe malicieuse absente.", "No Cunning Strike feature.");
                if (chosen.Id is null)
                    return LocalizedText.Create(l => l.Pick($"Effet de Frappe malicieuse inconnu : « {effect} » (croc-en-jambe, repli).", $"Unknown Cunning Strike effect: \"{effect}\" (trip, withdraw)."));
                if (c.SneakAttackTurn == context.Turn.Number)
                    return T("L’Attaque sournoise de ce tour est déjà faite.", "This turn’s Sneak Attack is already dealt.");
                if (c.CunningStrike == effect || c.CunningStrike2 == effect)
                    return T("Cet effet est déjà prévu.", "This effect is already planned.");
                if (c.CunningStrike is not null && (context.Stats.ImprovedCunningStrikeSource is null || c.CunningStrike2 is not null))
                    return T("Un seul effet de Frappe malicieuse peut être prévu (Frappe malicieuse améliorée requise pour un second).",
                        "Only one Cunning Strike effect can be planned (Improved Cunning Strike is needed for a second).");
                int planned = (c.CunningStrike is null ? 0 : options.First(e => e.Id == c.CunningStrike).Cost) + chosen.Cost;
                if (planned > sneak.Count)
                    return LocalizedText.Create(l => l.Pick($"Pas assez de dés d’Attaque sournoise ({sneak.Count}d6) pour ce coût.", $"Not enough Sneak Attack dice ({sneak.Count}d6) for this cost."));
                return effect == "withdraw" && context.Turn.Speed == 0 ? T("Repli impossible avec une Vitesse de 0.", "No Withdraw with a Speed of 0.") : null;
            },
            // Added to this turn's Sneak Attack, its die cost removed first.
            Run = (context, use, _) =>
            {
                var c = context.Turn!.Actor;
                var (id, name, cost) = CunningEffects(context.Stats).First(e => e.Id == use.Option);
                if (c.CunningStrike is null)
                    c.CunningStrike = id;
                else
                    c.CunningStrike2 = id;
                var source = context.Stats.CunningStrikeSource!;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} : {name[l]} avec la prochaine Attaque sournoise de ce tour ({cost}d6 de moins).",
                    $"{context.ActorName[l]} — {source[l]}: {name[l]} with this turn’s next Sneak Attack ({cost}d6 less).")));
            },
        },
        new()
        {
            Id = "steady-aim",
            Name = T("Visée appliquée", "Steady Aim"),
            Scope = AbilityScope.Fight,
            Command = "aim",
            Aliases = ["visee", "viseeappliquee", "aim", "steadyaim"],
            Owned = stats => stats.SteadyAimSource is not null,
            Summary = T("Action Bonus : Avantage à la prochaine attaque de ce tour, Vitesse 0", "Bonus Action: Advantage on the next attack this turn, Speed 0"),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn!.Moved ? T("Visée appliquée exige de ne pas s’être déplacé à ce tour.", "Steady Aim requires not having moved this turn.")
                : context.Turn.Actor.SteadyAimTurn == context.Turn.Number ? T("Visée appliquée est déjà utilisée à ce tour.", "Steady Aim is already used this turn.")
                : null,
            Run = (context, _, _) =>
            {
                var turn = context.Turn!;
                turn.Actor.SteadyAimTurn = turn.Number;
                turn.HoldStill();
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Visée appliquée : Avantage à sa prochaine attaque de ce tour, Vitesse 0.",
                    $"{context.ActorName[l]} — Steady Aim: Advantage on their next attack this turn, Speed 0.")));
            },
        },

        // ───────────── Species traits ─────────────
        new()
        {
            Id = "breath-weapon",
            Name = T("Souffle", "Breath Weapon"),
            Scope = AbilityScope.Fight,
            // "souffle" is the Dragon's Breath spell's: "exhaler cône", "exhale line".
            Command = "exhale",
            Aliases = ["exhaler", "exhale", "souffledrakeide", "breathweapon"],
            Owned = stats => stats.BreathWeapon is not null,
            Summary = T("À la place d’une attaque : Cône de 4,50 m ou Ligne de 9 m, JS de Dextérité, dégâts de l’ascendance", "In place of an attack: 15-foot Cone or 30-foot Line, Dexterity save, the ancestry’s damage"),
            Options = _ => ["cone", "line"],
            ParseOption = words => Has(words, "ligne", "line") ? "line" : "cone",
            Label = (fight, shape) => LocalizedText.Create(l => (shape == "line" ? l.Pick("Souffle : ligne", "Breath Weapon: line") : l.Pick("Souffle : cône", "Breath Weapon: cone"))
                + $" (×{fight.RemainingBreathWeapons})"),
            Hint = (fight, shape) => LocalizedText.Create(l => l.Pick("Attaque (une des attaques) : ", "Attack (one of the attacks): ")
                + (shape == "line" ? l.Pick("Ligne de 9 m, les deux adversaires les plus proches", "30-foot Line, the two nearest enemies") : l.Pick("Cône de 4,50 m, les adversaires au contact", "15-foot Cone, the enemies in melee"))
                + $", {fight.Stats().BreathWeaponDice} {RulesText.Name(fight.Stats().BreathWeaponType)[l]}"),
            Feature = stats => stats.BreathWeapon,
            Area = BreathArea,
            NoUseLeft = T("Plus d’utilisation de Souffle (Repos long nécessaire).", "No Breath Weapon use left (Long Rest needed)."),
            Check = (context, use, _) => context.Turn!.Actor.WildShapeForm is not null ? T("Pas de Souffle sous une Forme sauvage.", "No Breath Weapon in a Wild Shape.")
                // In place of one attack of the Attack action.
                : !context.Turn.CanSpendAttack ? T("Le Souffle remplace une attaque de l’action Attaque : l’action de ce tour est déjà utilisée.",
                    "The Breath Weapon replaces an attack of the Attack action: this turn’s action is already used.")
                : CanBreathe(context, use.Option) ? null
                : use.Option == "line" ? T("Aucun adversaire à moins de 9 m.", "No enemy within 30 feet.")
                : T("Aucun adversaire dans le cône de 4,50 m (au contact).", "No enemy in the 15-foot Cone (in melee)."),
            // A 15-foot Cone (the enemies in melee) or a 30-foot Line (the two nearest enemies within 30 feet); Dexterity save
            // against 8 + Constitution + Proficiency Bonus, the damage of the Draconic Ancestry (1d10, 2d10 from level 5), half
            // on a success.
            Run = (context, use, feature) =>
            {
                var turn = context.Turn!;
                var stats = context.Stats;
                bool line = use.Option == "line";
                turn.SpendAttack();
                turn.Reveal(T("souffle", "breath"));
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                var type = stats.BreathWeaponType;
                int dc = 8 + stats.AbilityModifier(Abilities.Ability.Constitution) + stats.ProficiencyBonus;
                var (value, text) = turn.Roll(stats.BreathWeaponDice);
                var area = line ? T("une Ligne de 9 m", "a 30-foot Line") : T("un Cône de 4,50 m", "a 15-foot Cone");
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Souffle ({RulesText.Name(type)[l]}) en {area[l]}, JS de Dextérité DD {dc}.",
                    $"{context.ActorName[l]} — Breath Weapon ({RulesText.Name(type)[l]}) in {area[l]}, Dexterity save DC {dc}.")));
                var source = new AttackOption
                {
                    Id = "breath-weapon",
                    Name = T("Souffle", "Breath Weapon"),
                    Melee = false,
                    BuildTest = () => new Checks.D20TestSetup(new Checks.D20TestSpec(Checks.D20TestKind.AttackRoll, Abilities.Ability.Constitution)),
                    DamageBonus = 0,
                    DamageType = type,
                };
                foreach (var t in BreathTargets(context, use.Option))
                {
                    bool failed = !context.Save(t, Abilities.Ability.Dexterity, dc);
                    int amount = failed ? value : value / 2;
                    if (amount > 0)
                        turn.Damage(t, source, amount, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
                }
            },
            // With two enemies or more in its reach.
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 1,
            Tactic = (fight, _) => fight.Grid is not null
                ? new[] { "cone", "line" }.OrderByDescending(shape => fight.WorthOf(BreathArea(shape))).FirstOrDefault(shape => fight.WorthOf(BreathArea(shape)) >= 2) is { } best ? new AbilityUse(Option: best) : null
                : fight.Enemies.Count(e => !e.Dead && fight.InMelee(e)) >= 2 ? new AbilityUse(Option: "cone") : null,
        },
        new()
        {
            Id = "clouds-jaunt",
            Name = T("Saut des nuées", "Cloud’s Jaunt"),
            Scope = AbilityScope.Fight,
            Command = "jaunt",
            Aliases = ["saut", "sautdesnuees", "nuees", "jaunt", "cloudsjaunt"],
            Feature = stats => stats.GiantBoon == "cloud" ? stats.GiantAncestry : null,
            NoUseLeft = T("Plus d’utilisation d’Ascendance gigante (Repos long nécessaire).", "No Giant Ancestry use left (Long Rest needed)."),
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : téléportation à 9 m, plus loin de chaque adversaire", "Bonus Action: teleport 30 feet, farther from every enemy"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Saut des nuées (×{fight.RemainingGiantAncestry})", $"Cloud’s Jaunt (×{fight.RemainingGiantAncestry})")),
            Check = (context, _, _) => context.Turn!.Actor.SwallowedBy is not null ? LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} est retenu.", $"{context.ActorName[l]} is held."))
                : context.Enemies.All(e => e.Feet > 30) ? T("Tous les adversaires sont déjà loin.", "Every enemy is already far away.")
                : null,
            // A 30-foot teleport: farther from every enemy, without Opportunity Attacks.
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.MoveAwayFromEnemies();
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Saut des nuées : téléportation à {RulesText.Distance(30, l)}, plus loin de chaque adversaire (sans attaque d’Opportunité).",
                    $"{context.ActorName[l]} — Cloud’s Jaunt: teleport up to {RulesText.Distance(30, l)}, farther from every enemy (no Opportunity Attacks).")));
            },
        },
        new()
        {
            Id = "adrenaline-rush",
            Name = T("Poussée d’adrénaline", "Adrenaline Rush"),
            Scope = AbilityScope.Fight,
            Command = "adrenaline",
            Aliases = ["adrenaline", "pousseedadrenaline", "pousseeadrenaline", "adrenalinerush", "rush"],
            Feature = stats => stats.AdrenalineRush,
            NoUseLeft = T("Plus d’utilisation de Poussée d’adrénaline (repos nécessaire).", "No Adrenaline Rush use left (rest needed)."),
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : Pointe et PV temporaires (bonus de maîtrise)", "Bonus Action: Dash and Temporary HP (Proficiency Bonus)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Poussée d’adrénaline (×{fight.RemainingAdrenalineRushes})", $"Adrenaline Rush (×{fight.RemainingAdrenalineRushes})")),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.Dash();
                int temp = context.Stats.ProficiencyBonus;
                context.GiveTemporaryHitPoints(temp);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Poussée d’adrénaline : action Pointe (action Bonus), {temp} points de vie temporaires.",
                    $"{context.ActorName[l]} — Adrenaline Rush: Dash action (Bonus Action), {temp} Temporary Hit Points.")));
            },
            // To reach an enemy too far for one move.
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 5,
            Tactic = (fight, pc) => fight.Enemies.Where(e => !e.Dead).All(e => fight.Distance(pc, e) >= Fight.Far) ? new AbilityUse() : null,
        },

        // ───────────── Aimed at an enemy (a button in each enemy's group) ─────────────
        new()
        {
            Id = "spiritual-weapon",
            Name = T("Arme spirituelle", "Spiritual Weapon"),
            Scope = AbilityScope.Fight,
            Command = "weapon",
            // "arme 2" / "weapon 2" are read by the fight commands themselves ("arme sacrée" is the Sacred Weapon).
            Aliases = ["armespirituelle", "spiritualweapon"],
            Owned = _ => true,
            TargetsEnemy = true,
            EnemyOnly = true,
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : l’arme spectrale attaque de nouveau : 1d8 + carac. d’incantation dégâts de force", "Bonus Action: the spectral weapon attacks again: 1d8 + spellcasting ability Force damage"),
            EnemyLabel = _ => T("Bonus : Arme spirituelle", "Bonus: Spiritual Weapon"),
            Check = (context, use, _) =>
            {
                if (SpiritualWeaponSpell(context) is not { } known)
                    return T("Aucune arme spirituelle en jeu.", "No Spiritual Weapon in play.");
                var target = use.EnemyId is null ? context.Enemies.OrderBy(e => e.Feet).ThenBy(e => e.HitPoints).FirstOrDefault() : Enemy(context, use);
                return target is null ? T("Cible invalide.", "Invalid target.")
                    : target.Feet > (known.Spell.RangeFeet ?? 0)
                        ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} est trop loin de l’arme spirituelle.", $"{target.Name[l]} is too far from the Spiritual Weapon."))
                    : null;
            },
            // The weapon moves and attacks again, on a later turn.
            Run = (context, use, _) =>
            {
                var known = SpiritualWeaponSpell(context)!;
                var target = use.EnemyId is null ? context.Enemies.OrderBy(e => e.Feet).ThenBy(e => e.HitPoints).First() : Enemy(context, use)!;
                context.Hostile();
                context.Turn!.Attack(target, context.Turn.SpellAttack(known));
            },
            TacticPhase = AbilityTacticPhase.Summon,
            Tactic = (_, _) => new AbilityUse(),
        },
        new()
        {
            Id = "flurry-of-blows",
            Name = T("Déluge de coups", "Flurry of Blows"),
            Scope = AbilityScope.Fight,
            Command = "flurry",
            Aliases = ["deluge", "delugedecoups", "flurry", "flurryofblows"],
            Owned = stats => stats.MartialArtsActive,
            TargetsEnemy = true,
            Summary = T("1 point de Credo, action Bonus : deux attaques à mains nues", "1 Focus Point, Bonus Action: two Unarmed Strikes"),
            EnemyLabel = fight => LocalizedText.Create(l => l.Pick($"Déluge de coups (×{fight.RemainingFocus})", $"Flurry of Blows (×{fight.RemainingFocus})")),
            // "déluge 1 renversement", "flurry 1 push": an Open Hand Technique effect.
            ParseOption = words =>
            {
                var effect = words.Select(RulesText.Normalize).ToList();
                return effect.Any(w => w is "renversement" or "topple") ? "topple"
                    : effect.Any(w => w is "bourrade" or "push") ? "push"
                    : effect.Any(w => w is "hesitation" or "addle") ? "addle" : null;
            },
            EnemyOnly = true,
            Cost = AbilityCost.BonusAction,
            Check = (context, use, _) => context.Stats.Focus is not { } focus || context.Stats.RemainingUses(focus) == 0 ? T("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).")
                : use.Option is { } effect && Fight.OpenHandEffects.All(e => e.Id != effect)
                    ? LocalizedText.Create(l => l.Pick($"Effet inconnu : « {effect} » (renversement, bourrade, hésitation).", $"Unknown effect: \"{effect}\" (topple, push, addle)."))
                : CannotStrikeUnarmed(context, use),
            // Two Unarmed Strikes (three with Heightened Focus), the next enemy in melee once the target falls; with the Open
            // Hand Technique, the effect on each hit (FightMonk.cs's MonkOnHit).
            Run = (context, use, _) =>
            {
                var turn = context.Turn!;
                var pc = turn.Actor;
                var target = MeleeTarget(context, use)!;
                context.Sheet = context.Sheet.WithExpendedUse(Characters.CharacterStats.FocusId);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Déluge de coups (1 point de Credo).", $"{context.ActorName[l]} — Flurry of Blows (1 Focus Point).")));
                pc.OpenHandEffect = use.Option ?? "topple";
                int strikes = context.Stats.HeightenedFocusSource is null ? 2 : 3;
                for (int i = 0; i < strikes && !turn.Over && !pc.IsDown; i++)
                {
                    if (turn.Find(target).Dead)
                    {
                        if (MeleeTarget(context, new AbilityUse()) is not { } next)
                            break;
                        target = next;
                    }
                    turn.Attack(target, Unarmed(context), AbilityAttack.Flurry);
                }
                pc.OpenHandEffect = null;
            },
            TacticPhase = AbilityTacticPhase.Bonus,
            TacticRank = 0,
            Tactic = (_, _) => new AbilityUse(),
        },
        new()
        {
            Id = "martial-arts-strike",
            Name = T("Mains nues (Arts martiaux)", "Unarmed Strike (Martial Arts)"),
            Scope = AbilityScope.Fight,
            Command = "unarmed",
            Aliases = ["mains", "mainsnues", "unarmed", "punch"],
            Owned = stats => stats.MartialArtsActive,
            TargetsEnemy = true,
            Summary = T("Arts martiaux : une attaque à mains nues par une action Bonus", "Martial Arts: an Unarmed Strike as a Bonus Action"),
            EnemyLabel = _ => T("Bonus : mains nues", "Bonus: Unarmed Strike"),
            EnemyOnly = true,
            Cost = AbilityCost.BonusAction,
            Check = (context, use, _) => CannotStrikeUnarmed(context, use),
            Run = (context, use, _) => context.Turn!.Attack(MeleeTarget(context, use)!, Unarmed(context), AbilityAttack.BonusUnarmed),
            TacticPhase = AbilityTacticPhase.Bonus,
            TacticRank = 1,
            Tactic = (_, _) => new AbilityUse(),
        },
        new()
        {
            Id = "lands-aid",
            Name = T("Aval de la terre", "Land’s Aid"),
            Scope = AbilityScope.Fight,
            Command = "lands aid",
            Aliases = ["aval", "avaldelaterre", "terre", "landsaid", "lands"],
            Owned = stats => stats.LandsAidSource is not null,
            TargetsEnemy = true,
            EnemyOnly = true,
            Cost = AbilityCost.MagicAction,
            Summary = T("Action Magie, Forme sauvage : JS de Constitution, 2d6 nécrotiques ; 2d6 PV si au contact", "Magic action, Wild Shape: Constitution save, 2d6 Necrotic; 2d6 HP if in melee"),
            EnemyLabel = fight => LocalizedText.Create(l => l.Pick($"Aval de la terre (×{fight.RemainingWildShapes})", $"Land’s Aid (×{fight.RemainingWildShapes})")),
            Check = (context, use, _) => !WildShapeUses.CanSpend(context.Stats) ? T("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).")
                : LandsAidTarget(context, use) is not { } target ? T("Cible invalide.", "Invalid target.")
                : target.Feet > 60 ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à plus de 18 m.", $"{target.Name[l]} is more than 60 feet away."))
                : null,
            // The enemies at the target's distance make a Constitution save (Necrotic damage, half on a success); the Druid
            // regains as many dice of Hit Points when the Sphere is in melee (where they stand). 2d6, one more d6 at Druid
            // levels 10 and 14.
            Run = (context, use, _) =>
            {
                var turn = context.Turn!;
                var target = LandsAidTarget(context, use)!;
                WildShapeUses.Spend(context);
                var source = context.Stats.LandsAidSource!;
                int dc = context.Stats.SpellSaveDc(Abilities.Ability.Wisdom);
                int level = context.Stats.ClassLevel("druid");
                var dice = $"{2 + (level >= 10 ? 1 : 0) + (level >= 14 ? 1 : 0)}d6";
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} (une utilisation de Forme sauvage).", $"{context.ActorName[l]} — {source[l]} (a use of Wild Shape).")));
                var (value, text) = turn.Roll(dice);
                bool includesPc = target.Feet <= 5;
                foreach (var t in context.Enemies.Where(e => e.Feet == target.Feet).ToList())
                {
                    bool failed = !context.Save(t, Abilities.Ability.Constitution, dc, magical: true);
                    int amount = failed ? value : value / 2;
                    if (amount > 0)
                        context.Damage(t, amount, Definitions.DamageType.Necrotic, source, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
                }
                if (includesPc && !turn.Actor.Dead)
                {
                    var (heal, healText) = turn.Roll(dice);
                    var (now, healed) = context.Heal(context.Party[0], heal);
                    context.Say(LocalizedText.Create(l => l.Pick($"  {healText} → +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}).", $"  {healText} → +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}).")));
                }
            },
        },
        new()
        {
            Id = "vampiric-touch",
            Name = T("Caresse du vampire", "Vampiric Touch"),
            Scope = AbilityScope.Fight,
            Command = "touch",
            Aliases = ["caresse", "caressevampire", "caressedu", "touch", "vampirictouch", "vampiric"],
            Owned = _ => true,
            TargetsEnemy = true,
            EnemyOnly = true,
            Cost = AbilityCost.MagicAction,
            Summary = T("Action Magie : attaque de sort au corps à corps, dégâts nécrotiques, récupère la moitié en PV", "Magic action: melee spell attack, Necrotic damage, regain half as HP"),
            Check = (context, use, _) => VampiricTouchSpell(context) is null ? T("Aucune Caresse du vampire en cours.", "No Vampiric Touch in effect.")
                : VampiricTarget(context, use) is not { } target ? T("Aucun adversaire au contact.", "No enemy in melee.")
                : target.Feet > 5 ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} est hors d’allonge : approchez-vous d’abord.", $"{target.Name[l]} is out of reach: move closer first."))
                : null,
            // The melee spell attack again (Magic action on a later turn, no spell slot); half the damage dealt is regained.
            Run = (context, use, _) =>
            {
                var turn = context.Turn!;
                var known = VampiricTouchSpell(context)!;
                var target = VampiricTarget(context, use)!;
                context.Hostile();
                int before = turn.Find(target).HitPoints;
                if (turn.Attack(target, turn.SpellAttack(known)))
                    turn.DrainLife(known.Spell, before - turn.Find(target).HitPoints);
            },
            TacticPhase = AbilityTacticPhase.Magic,
            Tactic = (_, _) => new AbilityUse(),
        },
    ];
}
