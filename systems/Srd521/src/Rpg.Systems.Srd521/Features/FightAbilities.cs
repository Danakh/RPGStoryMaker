using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// The class abilities of the registry whose rules are still written as methods of <see cref="Fight"/> (they only exist in
/// fights and touch its state: enemies, the turn, the combatant's flags). The registry already holds what the fight derives
/// from a definition — the command and its aliases, the button and its hint —; their rules move to
/// <see cref="IRulesContext"/> when the context can express them (docs/ARCHITECTURE.md, T5).
/// Abilities aimed at an enemy (Divine Spark, Flurry of Blows, Land's Aid…) are not here yet: their buttons belong to each
/// enemy's group.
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
        },
        new()
        {
            Id = "wild-shape",
            Name = T("Forme sauvage", "Wild Shape"),
            Scope = AbilityScope.Fight,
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
        },
        new()
        {
            Id = "rage",
            Name = T("Rage", "Rage"),
            Scope = AbilityScope.Fight,
            Command = "rage",
            Aliases = ["rage"],
            Owned = stats => stats.Rage is not null,
            Summary = T("Action Bonus : Résistance aux dégâts contondants, perforants et tranchants, dégâts de Rage", "Bonus Action: Resistance to Bludgeoning, Piercing and Slashing damage, Rage Damage"),
            Label = (fight, _) => LocalizedText.Create(_ => $"Rage (×{fight.RemainingRages})"),
            FightCheck = (fight, _) => fight.CanRage(),
            FightRun = (fight, _) => fight.Rage(),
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
            Summary = T("Avec la prochaine Attaque sournoise (1d6 de moins)", "With the next Sneak Attack (1d6 less)"),
            Options = _ => [.. Fight.CunningStrikeEffects.Select(e => e.Id)],
            // "frappe croc-en-jambe", "frappe repli", "strike trip", "strike withdraw".
            ParseOption = words =>
            {
                var effect = string.Concat(words.Select(RulesText.Normalize));
                return effect.Contains("croc", StringComparison.Ordinal) || effect.Contains("trip", StringComparison.Ordinal) ? "trip"
                    : effect.Contains("repli", StringComparison.Ordinal) || effect.Contains("withdraw", StringComparison.Ordinal) ? "withdraw"
                    : effect;
            },
            Label = (_, effect) => Fight.CunningStrikeEffects.FirstOrDefault(e => e.Id == effect).Name is { } name
                ? LocalizedText.Create(l => l.Pick($"Frappe malicieuse : {name[l]}", $"Cunning Strike: {name[l]}")) : T("Frappe malicieuse", "Cunning Strike"),
            Hint = (_, effect) => effect == "trip"
                ? T("Avec la prochaine Attaque sournoise (1d6 de moins) : JS de Dextérité ou À terre", "With the next Sneak Attack (1d6 less): Dexterity save or Prone")
                : T("Avec la prochaine Attaque sournoise (1d6 de moins) : se replier sans attaque d’Opportunité", "With the next Sneak Attack (1d6 less): withdraw without Opportunity Attacks"),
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
    ];
}
