using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// The class abilities of the registry whose rules are still written as methods of <see cref="Fight"/> (they only exist in
/// fights and touch its state: enemies, the turn, the combatant's flags). The registry already holds what the fight derives
/// from a definition — the command and its aliases, the button and its hint —; their rules move to
/// <see cref="IRulesContext"/> when the context can express them (docs/ARCHITECTURE.md, T5). Those aimed at an enemy
/// (<see cref="AbilityDefinition.TargetsEnemy"/>: Flurry of Blows, Land's Aid…) name their method with
/// <see cref="AbilityDefinition.EnemyCheck"/> / <see cref="AbilityDefinition.EnemyRun"/>; their buttons go to each enemy's group.
/// </summary>
internal static class FightAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    private static bool Has(string[] words, params string[] any) => words.Select(RulesText.Normalize).Any(any.Contains);

    private static readonly string[] Reverting = ["humaine", "reprendre", "fin", "revert", "end"];

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "action-surge",
            Name = T("Fougue", "Action Surge"),
            Scope = AbilityScope.Fight,
            Command = "action surge",
            Aliases = ["fougue", "actionsurge", "surge"],
            Owned = stats => stats.ActionSurge is not null,
            Tactic = (fight, pc) => fight.Enemies.Any(e => !e.Dead) ? new AbilityUse() : null,
            Summary = T("Une action de plus ce tour-ci (pas l’action Magie)", "One more action this turn (not the Magic action)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Fougue (×{fight.RemainingActionSurges})", $"Action Surge (×{fight.RemainingActionSurges})")),
            // Offered once the turn's action is spent: it gives one more.
            FightCheck = (fight, _) => fight.Current is { ActionUsed: true, AttacksLeft: 0, SurgeUsed: false } && fight.RemainingActionSurges > 0
                ? null : T("Utilisez d’abord l’action du tour : Fougue en donne une de plus.", "Use the turn’s action first: Action Surge gives one more."),
            FightRun = (fight, _) => fight.ActionSurge(),
        },
        new()
        {
            Id = "turn-undead",
            Name = T("Renvoi des morts-vivants", "Turn Undead"),
            Scope = AbilityScope.Fight,
            Command = "turn undead",
            Aliases = ["renvoi", "turnundead"],
            Owned = stats => stats.ChannelDivinity is not null && stats.ChannelDivinityEffects.Contains("turnUndead"),
            Summary = T("Action Magie, Conduit divin : les Morts-vivants à 9 m fuient (JS de Sag)", "Magic action, Channel Divinity: Undead within 30 ft flee (Wis save)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Renvoi des morts-vivants (×{fight.RemainingChannelDivinity})", $"Turn Undead (×{fight.RemainingChannelDivinity})")),
            FightCheck = (fight, _) => fight.CanTurnUndead(),
            FightRun = (fight, _) => fight.TurnUndead(),
            // When Bloodied or facing several Undead nearby.
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 0,
            Tactic = (fight, pc) => pc.Bloodied || fight.Enemies.Count(e => !e.Dead && e.TurnedUntilRound == 0 && e.Range != CombatRange.Far
                && e.Monster?.IsOfType("Undead") == true) >= 2 ? new AbilityUse() : null,
        },
        new()
        {
            Id = "wild-shape",
            Name = T("Forme sauvage", "Wild Shape"),
            // Outside fights too: the form lasts its hours and goes on in the next fight.
            Scope = AbilityScope.Both,
            Feature = stats => stats.WildShape,
            NoUseLeft = T("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed)."),
            Check = (context, use, _) =>
            {
                var forms = context.Stats.WildShapeForms;
                var catalog = Content.ContentLoader.LoadSrd();
                var key = RulesText.Normalize(use.Option ?? "");
                if (forms.FirstOrDefault(id => id == use.Option || RulesText.Normalize(catalog.Monsters[id].Name.French) == key || RulesText.Normalize(catalog.Monsters[id].Name.English) == key) is not { } form)
                    return LocalizedText.Create(l => l.Pick($"Forme inconnue : « {use.Option} ». Formes connues : {string.Join(", ", forms.Select(id => catalog.Monsters[id].Name[l]))}.",
                        $"Unknown form: \"{use.Option}\". Known forms: {string.Join(", ", forms.Select(id => catalog.Monsters[id].Name[l]))}."));
                return context.Sheet.WildShapeForm == form ? T("Vous avez déjà cette forme.", "You already have this form.") : null;
            },
            Run = (context, use, feature) =>
            {
                var catalog = Content.ContentLoader.LoadSrd();
                var key = RulesText.Normalize(use.Option ?? "");
                var beast = context.Stats.WildShapeForms.Select(id => catalog.Monsters[id])
                    .First(m => m.Id == use.Option || RulesText.Normalize(m.Name.French) == key || RulesText.Normalize(m.Name.English) == key);
                // SRD "Wild Shape": hours equal to half the Druid level.
                int minutes = Math.Max(1, context.Stats.ClassLevel("druid") / 2) * 60;
                context.Sheet = (context.Sheet.WithExpendedUse(feature.Id) with { WildShapeForm = beast.Id })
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
            FightCheck = (fight, form) => Reverting.Contains(RulesText.Normalize(form ?? "")) ? fight.CanLeaveWildShape() : fight.CanWildShape(form ?? ""),
            FightRun = (fight, form) =>
            {
                if (Reverting.Contains(RulesText.Normalize(form ?? "")))
                    fight.LeaveWildShape();
                else
                    fight.WildShape(form ?? "");
            },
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
            FightCheck = (fight, _) => fight.CanLeaveWildShape(),
            FightRun = (fight, _) => fight.LeaveWildShape(),
        },
        new()
        {
            Id = "innate-sorcery",
            Name = T("Sorcellerie innée", "Innate Sorcery"),
            Scope = AbilityScope.Fight,
            Command = "innate",
            Aliases = ["innee", "sorcellerieinnee", "innate", "innatesorcery"],
            Owned = stats => stats.InnateSorcery is not null,
            Summary = T("Action Bonus : DD des sorts +1, Avantage aux attaques de sort", "Bonus Action: spell save DC +1, Advantage on spell attacks"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Sorcellerie innée (×{fight.RemainingInnateSorcery})", $"Innate Sorcery (×{fight.RemainingInnateSorcery})")),
            FightCheck = (fight, _) => fight.CanInnateSorcery(),
            FightRun = (fight, _) => fight.InnateSorcery(),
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
            FightCheck = (fight, _) => fight.CanDragonsBreath(),
            FightRun = (fight, _) => fight.DragonsBreath(),
        },
        new()
        {
            Id = "patient-defense",
            Name = T("Patience défensive", "Patient Defense"),
            Scope = AbilityScope.Fight,
            Command = "patient",
            Aliases = ["patience", "patiencedefensive", "patient", "patientdefense"],
            Owned = stats => stats.MartialArtsSource is not null,
            Summary = T("Action Bonus : Désengagement", "Bonus Action: Disengage"),
            Options = _ => ["", "focus"],
            ParseOption = words => Has(words, "credo", "focus") ? "focus" : "",
            Label = (_, option) => option == "focus" ? T("Patience défensive (Credo)", "Patient Defense (Focus)") : T("Patience défensive", "Patient Defense"),
            Hint = (_, option) => option == "focus" ? T("1 point de Credo : Désengagement et Esquive", "1 Focus Point: Disengage and Dodge") : T("Action Bonus : Désengagement", "Bonus Action: Disengage"),
            FightCheck = (fight, option) => fight.CanMonkMove(option == "focus"),
            FightRun = (fight, option) => fight.PatientDefense(option == "focus"),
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
            FightCheck = (fight, option) => fight.CanMonkMove(option == "focus"),
            FightRun = (fight, option) => fight.StepOfTheWind(option == "focus"),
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
            FightCheck = (fight, _) => fight.CanStunningStrike(),
            FightRun = (fight, _) => fight.StunningStrike(),
            // While Focus Points remain for Flurry of Blows too.
            TacticPhase = AbilityTacticPhase.Opening,
            Tactic = (fight, _) => fight.RemainingFocus > 1 && fight.Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "sacred-weapon",
            Name = T("Arme sacrée", "Sacred Weapon"),
            Scope = AbilityScope.Fight,
            Command = "sacred weapon",
            // "arme sacrée" is read by the fight commands themselves: "arme" alone is the Spiritual Weapon.
            Aliases = ["sacred", "sacredweapon"],
            Owned = stats => stats.ChannelDivinity is not null && stats.ChannelDivinityEffects.Contains("sacredWeapon"),
            Summary = T("Conduit divin : + Charisme aux attaques au corps à corps", "Channel Divinity: + Charisma to melee attacks"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Arme sacrée (×{fight.RemainingChannelDivinity})", $"Sacred Weapon (×{fight.RemainingChannelDivinity})")),
            FightCheck = (fight, _) => fight.CanSacredWeapon(),
            FightRun = (fight, _) => fight.SacredWeapon(),
            TacticPhase = AbilityTacticPhase.Weapon,
            Tactic = (fight, _) => fight.Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "rage",
            Name = T("Rage", "Rage"),
            // Outside fights too (forcing a door): 10 minutes, Advantage on Strength checks and saves; it goes on in the next fight.
            Scope = AbilityScope.Both,
            Feature = stats => stats.Rage,
            NoUseLeft = T("Plus d’utilisation de Rage (repos nécessaire).", "No Rage use left (rest needed)."),
            Check = (context, _, _) => context.Sheet.Raging ? T("Déjà en Rage.", "Already raging.") : null,
            Run = (context, _, feature) =>
            {
                context.Sheet = (context.Sheet.WithExpendedUse(feature.Id) with { Raging = true })
                    .WithEffect(new Characters.TimedEffect(Characters.TimedEffect.OfAbility("rage"), Characters.EffectEnd.Timer, 10));
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} entre en Rage (10 minutes) : Avantage aux tests et jets de sauvegarde de Force ; la Rage continue si un combat éclate.",
                    $"{context.ActorName[l]} enters a Rage (10 minutes): Advantage on Strength checks and saving throws; the Rage goes on if a fight breaks out.")));
            },
            Command = "rage",
            Aliases = ["rage"],
            Owned = stats => stats.Rage is not null,
            Summary = T("Action Bonus : Résistance aux dégâts contondants, perforants et tranchants, dégâts de Rage", "Bonus Action: Resistance to Bludgeoning, Piercing and Slashing damage, Rage Damage"),
            Label = (fight, _) => LocalizedText.Create(_ => $"Rage (×{fight.RemainingRages})"),
            FightCheck = (fight, _) => fight.CanRage(),
            FightRun = (fight, _) => fight.Rage(),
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
            FightCheck = (fight, _) => fight.CanRecklessAttack(),
            FightRun = (fight, _) => fight.RecklessAttack(),
            // While not Bloodied, with an enemy within reach of a move.
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 1,
            Tactic = (fight, pc) => !pc.Bloodied && fight.Enemies.Any(e => !e.Dead && e.Range != CombatRange.Far) ? new AbilityUse() : null,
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
            FightCheck = (fight, _) => fight.CanExtendRage(),
            FightRun = (fight, _) => fight.ExtendRage(),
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
            FightCheck = (fight, effect) => fight.CanCunningStrike(effect ?? ""),
            FightRun = (fight, effect) => fight.CunningStrike(effect ?? ""),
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
            FightCheck = (fight, _) => fight.CanSteadyAim(),
            FightRun = (fight, _) => fight.SteadyAim(),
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
            FightCheck = (fight, shape) => fight.CanBreathWeapon(shape),
            FightRun = (fight, shape) => fight.BreathWeapon(shape),
            // With two enemies or more in its reach.
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 1,
            Tactic = (fight, _) => fight.Enemies.Count(e => !e.Dead && fight.RangeOf(e) == CombatRange.Melee) >= 2 ? new AbilityUse(Option: "cone") : null,
        },
        new()
        {
            Id = "clouds-jaunt",
            Name = T("Saut des nuées", "Cloud’s Jaunt"),
            Scope = AbilityScope.Fight,
            Command = "jaunt",
            Aliases = ["saut", "sautdesnuees", "nuees", "jaunt", "cloudsjaunt"],
            Owned = stats => stats.GiantBoon == "cloud",
            Summary = T("Action Bonus : téléportation à 9 m, plus loin de chaque adversaire", "Bonus Action: teleport 30 feet, farther from every enemy"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Saut des nuées (×{fight.RemainingGiantAncestry})", $"Cloud’s Jaunt (×{fight.RemainingGiantAncestry})")),
            FightCheck = (fight, _) => fight.CanCloudsJaunt(),
            FightRun = (fight, _) => fight.CloudsJaunt(),
        },
        new()
        {
            Id = "adrenaline-rush",
            Name = T("Poussée d’adrénaline", "Adrenaline Rush"),
            Scope = AbilityScope.Fight,
            Command = "adrenaline",
            Aliases = ["adrenaline", "pousseedadrenaline", "pousseeadrenaline", "adrenalinerush", "rush"],
            Owned = stats => stats.AdrenalineRush is not null,
            Summary = T("Action Bonus : Pointe et PV temporaires (bonus de maîtrise)", "Bonus Action: Dash and Temporary HP (Proficiency Bonus)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Poussée d’adrénaline (×{fight.RemainingAdrenalineRushes})", $"Adrenaline Rush (×{fight.RemainingAdrenalineRushes})")),
            FightCheck = (fight, _) => fight.CanAdrenalineRush(),
            FightRun = (fight, _) => fight.AdrenalineRush(),
            // To reach an enemy too far for one move.
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 5,
            Tactic = (fight, _) => fight.Enemies.Where(e => !e.Dead).All(e => fight.RangeOf(e) == CombatRange.Far) ? new AbilityUse() : null,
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
            Summary = T("Action Bonus : l’arme spectrale attaque de nouveau : 1d8 + carac. d’incantation dégâts de force", "Bonus Action: the spectral weapon attacks again: 1d8 + spellcasting ability Force damage"),
            EnemyLabel = _ => T("Bonus : Arme spirituelle", "Bonus: Spiritual Weapon"),
            EnemyCheck = (fight, enemy, _) => fight.CanSpiritualWeapon(enemy),
            EnemyRun = (fight, enemy, _) => fight.SpiritualWeapon(enemy),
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
            EnemyCheck = (fight, enemy, _) => fight.CanFlurryOfBlows(enemy),
            EnemyRun = (fight, enemy, effect) => fight.FlurryOfBlows(enemy, effect),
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
            EnemyCheck = (fight, enemy, _) => fight.CanBonusUnarmedStrike(enemy),
            EnemyRun = (fight, enemy, _) => fight.BonusUnarmedStrike(enemy),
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
            Owned = stats => stats.WildShape is not null,
            TargetsEnemy = true,
            Summary = T("Action Magie, Forme sauvage : JS de Constitution, 2d6 nécrotiques ; 2d6 PV si au contact", "Magic action, Wild Shape: Constitution save, 2d6 Necrotic; 2d6 HP if in melee"),
            EnemyLabel = fight => LocalizedText.Create(l => l.Pick($"Aval de la terre (×{fight.RemainingWildShapes})", $"Land’s Aid (×{fight.RemainingWildShapes})")),
            EnemyCheck = (fight, enemy, _) => fight.CanLandsAid(enemy),
            EnemyRun = (fight, enemy, _) => fight.LandsAid(enemy),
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
            Summary = T("Action Magie : attaque de sort au corps à corps, dégâts nécrotiques, récupère la moitié en PV", "Magic action: melee spell attack, Necrotic damage, regain half as HP"),
            EnemyCheck = (fight, enemy, _) => fight.CanVampiricTouch(enemy),
            EnemyRun = (fight, enemy, _) => fight.VampiricTouch(enemy),
            TacticPhase = AbilityTacticPhase.Magic,
            Tactic = (_, _) => new AbilityUse(),
        },
    ];
}
