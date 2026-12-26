using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// A spell with a <see cref="SpellSpecialEffect"/> in a fight: one handler per effect id, registered in
/// <see cref="Fight.SpecialSpells"/>, says what the spell needs (an enemy, an ally, whether it has a use in fights), what
/// stops it now, what it does when cast, when its lasting effect starts and when it ends. Nothing else in the fight reads a
/// special spell's id.
/// </summary>
internal sealed record SpecialSpell(string Id)
{
    /// <summary>Aimed at an enemy (Command, Sleep, Hunter's Mark, Hex).</summary>
    public bool NeedsEnemy { get; init; }

    /// <summary>May be cast on a member of the party (Spare the Dying).</summary>
    public bool TargetsAlly { get; init; }

    /// <summary>Its ally must be dying (Spare the Dying): by default, the first one dying.</summary>
    public bool TargetsDying { get; init; }

    /// <summary>Its ally must be dead (Revivify): by default, the first one fallen.</summary>
    public bool TargetsDead { get; init; }

    /// <summary>No use in a fight (Goodberry, Guidance), or only by Reaction (Shield: cast by the engine).</summary>
    public bool NoUseInFights { get; init; }

    /// <summary>
    /// <see cref="Cast"/> reads only the caster, the target and the save DC of the <see cref="SpecialCast"/>, never the caster's
    /// sheet: a monster casts it at a creature of the party's side through the same handler (Harm, Power Word Stun).
    /// </summary>
    public bool ForMonsters { get; init; }

    /// <summary>Whether it is offered in this fight at all (Spare the Dying: only with companions); null: always.</summary>
    public Func<Fight, bool>? Offered { get; init; }

    /// <summary>
    /// Why it cannot be cast now at the creature given (its target — enemy or ally —, else the caster): nothing to cure,
    /// nothing to dispel, every enemy already far; null when it can.
    /// </summary>
    public Func<Fight, Combatant, SpellDefinition, LocalizedText?>? Check { get; init; }

    /// <summary>When its lasting effect starts (cast while not active): Aid's Hit Points, Haste's movement.</summary>
    public Action<Fight, Combatant>? Started { get; init; }

    /// <summary>When its Concentration ends (Invisibility's condition, Haste's lethargy).</summary>
    public Action<Fight, Combatant>? Ended { get; init; }

    /// <summary>What it does when cast (after the cost is paid and the lasting effect recorded).</summary>
    public required Action<Fight, SpecialCast> Cast { get; init; }
}

/// <summary>A special spell being cast: by <see cref="Caster"/>, with <see cref="Plan"/>, its save <see cref="Dc"/>, at <see cref="Target"/>.</summary>
internal sealed record SpecialCast(Combatant Caster, CastPlan Plan, int Dc, Combatant? Target)
{
    public SpellDefinition Spell => Plan.Spell.Spell;

    /// <summary>On a map, where the spell's area falls.</summary>
    public AreaPlacement? Placed { get; init; }

    /// <summary>Those its area catches on a map; null on zones.</summary>
    public IReadOnlyList<Combatant>? Caught => Placed?.Caught;

    /// <summary>"  Bénédiction : …", a line of the fight log about the spell.</summary>
    public LocalizedText Line(string french, string english) => LocalizedText.Create(l => $"  {Spell.Name[l]}{l.Pick(" : ", ": ")}{l.Pick(french, english)}");

    public LocalizedText Line(Func<Language, string> text) => LocalizedText.Create(l => $"  {Spell.Name[l]}{l.Pick(" : ", ": ")}{text(l)}");
}

public sealed partial class Fight
{
    /// <summary>The special spells' handlers, by effect id.</summary>
    internal static IReadOnlyDictionary<string, SpecialSpell> SpecialSpells { get; } = new SpecialSpell[]
    {
        new("stabilize")
        {
            TargetsAlly = true,
            TargetsDying = true,
            Offered = fight => fight.Companions.Count > 0,
            Cast = (fight, cast) =>
            {
                var dying = cast.Target ?? cast.Caster;
                dying.Stable = true;
                dying.DeathSaveSuccesses = dying.DeathSaveFailures = 0;
                fight.Say(cast.Line(l => l.Pick($"{dying.Name[l]} est Stabilisé.", $"{dying.Name[l]} is Stable.")));
            },
        },
        new("goodberry") { NoUseInFights = true, Cast = (_, _) => { } },
        // Mending (1 minute): out of fights, it removes a corroded weapon's or armor's penalty (Characters.Corrosion).
        new("mending") { NoUseInFights = true, Cast = (_, _) => { } },
        // False Life: 2d4 + 4 Temporary Hit Points (5 more per slot level above 1), kept if the caster already has more.
        new("false-life")
        {
            Cast = (fight, cast) =>
            {
                var (amount, dice) = Spellcasting.FalseLife(cast.Plan, fight._random);
                var pc = cast.Caster;
                fight.GiveTemporaryHitPoints(pc, amount);
                fight.Say(cast.Line(l => l.Pick($"{dice} = {amount} points de vie temporaires ({pc.TemporaryHitPoints}).", $"{dice} = {amount} Temporary Hit Points ({pc.TemporaryHitPoints}).")));
            },
        },
        // The steed of the slot's level joins the party's side, acting after its caster; it stays a follower after the fight (Magic.Summons).
        new("find-steed") { Cast = (fight, cast) => fight.SummonSteed(cast) },
        new("guidance") { NoUseInFights = true, Cast = (_, _) => { } },
        // Cast as a Reaction by the engine (Fight.TryShield).
        new("shield") { NoUseInFights = true, Cast = (_, _) => { } },
        new("bless") { Cast = (fight, cast) => fight.Say(cast.Line("+1d4 aux jets d’attaque et de sauvegarde (Concentration).", "+1d4 to attack rolls and saving throws (Concentration).")) },
        new("shield-of-faith") { Cast = (fight, cast) => fight.Say(cast.Line("+2 à la CA (Concentration).", "+2 to AC (Concentration).")) },
        // Always on another member of the party (Fight.PrepareCast refuses it without one): handled as a received spell.
        new("warding-bond")
        {
            Offered = fight => fight.Companions.Any(c => !c.Dead),
            Cast = (fight, cast) => fight.Say(cast.Line("+1 à la CA et aux JS de la cible, Résistance à tous les dégâts ; le lanceur subit les mêmes dégâts qu’elle.",
                "+1 to the target’s AC and saving throws, Resistance to all damage; the caster takes the same damage as it.")),
        },
        new("mage-armor") { Cast = (fight, cast) => fight.Say(cast.Line("CA de base 13 + Dextérité.", "base AC 13 + Dexterity.")) },
        new("resistance")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("les prochains dégâts subis sont réduits de 1d4 (une fois par tour, Concentration).",
                "the next damage taken is reduced by 1d4 (once per turn, Concentration).")),
        },
        new("sanctuary")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("un adversaire doit réussir un jet de sauvegarde de Sagesse pour vous attaquer ; le sort prend fin si vous attaquez ou infligez des dégâts.",
                "an enemy must succeed on a Wisdom saving throw to attack you; the spell ends if you attack or deal damage.")),
        },
        new("shillelagh") { Cast = (fight, cast) => fight.Say(cast.Line("gourdin ou bâton : caractéristique d’incantation, dé de dégâts d8.", "club or quarterstaff: spellcasting ability, d8 damage die.")) },
        new("aid")
        {
            Started = (fight, pc) =>
            {
                pc.MaxHitPoints = fight.Stats().MaxHitPoints;
                pc.HitPoints += Spellcasting.AidHitPointsOf(fight.ActorSheet, fight._catalog);
            },
            Cast = (fight, cast) => fight.Say(cast.Line(l => l.Pick(
                $"+{Spellcasting.AidHitPoints} PV maximum et actuels pendant 8 heures ({cast.Caster.HitPoints}/{cast.Caster.MaxHitPoints}).",
                $"+{Spellcasting.AidHitPoints} maximum and current HP for 8 hours ({cast.Caster.HitPoints}/{cast.Caster.MaxHitPoints})."))),
        },
        new("lesser-restoration")
        {
            Check = (_, pc, spell) => Spellcasting.RestorableConditions.Any(pc.Conditions.Has) ? null
                : LocalizedText.Create(l => l.Pick($"{pc.Name[l]} n’a aucun état que {spell.Name[l]} puisse guérir.", $"{pc.Name[l]} has no condition {spell.Name[l]} can end.")),
            Cast = (fight, cast) =>
            {
                var pc = cast.Caster;
                var condition = Spellcasting.RestorableConditions.First(pc.Conditions.Has);
                pc.Conditions = pc.Conditions.Without(condition);
                fight.Say(cast.Line(l => l.Pick($"fin de l’état {RulesText.Name(condition)[l]}.", $"the {RulesText.Name(condition)[l]} condition ends.")));
            },
        },
        // Remove Curse: every curse on the touched member of the party ends (a mummy's Rotting Fist).
        new("remove-curse")
        {
            TargetsAlly = true,
            Check = (_, who, spell) => Curses.Of(who.Sheet).Count > 0 ? null
                : LocalizedText.Create(l => l.Pick($"{who.Name[l]} n’est sous le coup d’aucune malédiction que {spell.Name[l]} puisse lever.", $"{who.Name[l]} has no curse {spell.Name[l]} can end.")),
            Cast = (fight, cast) =>
            {
                var who = cast.Target ?? cast.Caster;
                var (sheet, lifted) = Curses.Lift(who.Sheet);
                who.Sheet = sheet;
                fight.Say(cast.Line(l => $"{who.Name[l]} — {lifted?[l]}"));
            },
        },
        // Dispel Magic on an enemy: its Concentration spell ends (every spell of a monster is of level 3 or lower here), the
        // Sanctuary warding it and the Bless another monster gave it.
        new("dispel-magic")
        {
            NeedsEnemy = true,
            Check = (_, target, spell) => target.Concentration is not null || target.SanctuaryDc > 0 || target.BlessedBy is not null ? null
                : LocalizedText.Create(l => l.Pick($"Aucun sort à dissiper sur {target.Name[l]}.", $"No spell to dispel on {target.Name[l]}.")),
            Cast = (fight, cast) =>
            {
                var target = cast.Target!;
                fight.Say(cast.Line(l => target.Name[l] + "."));
                fight.DispelOn(target, cast.Spell.Name);
            },
        },
        new("invisibility")
        {
            Ended = (_, pc) => pc.Conditions = pc.Conditions.Without(Condition.Invisible),
            Cast = (fight, cast) =>
            {
                cast.Caster.Conditions = cast.Caster.Conditions.With(Condition.Invisible);
                fight.Say(cast.Line("Invisible (Concentration) ; le sort prend fin après un jet d’attaque, des dégâts infligés ou un autre sort.",
                    "Invisible (Concentration); the spell ends after an attack roll, dealing damage or casting another spell."));
            },
        },
        // Mislead: Invisible like Invisibility, plus an illusory double (told by the GM); Concentration, 1 hour.
        new("mislead")
        {
            Ended = (_, pc) => pc.Conditions = pc.Conditions.Without(Condition.Invisible),
            Cast = (fight, cast) =>
            {
                cast.Caster.Conditions = cast.Caster.Conditions.With(Condition.Invisible);
                fight.Say(cast.Line("Invisible tandis qu’un double illusoire se tient là où vous étiez (Concentration) ; l’invisibilité prend fin après un jet d’attaque, des dégâts infligés ou un sort.",
                    "Invisible while an illusory double stands where you were (Concentration); the invisibility ends after an attack roll, dealing damage or casting a spell."));
            },
        },
        new("dispel-evil-and-good")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Célestes, Élémentaires, Fées, Fiélons et Morts-vivants ont le Désavantage aux attaques contre vous (Concentration) ; Annulation d’enchantement et Renvoi sont racontés par le MJ.",
                "Celestials, Elementals, Fey, Fiends and Undead have Disadvantage on attacks against you (Concentration); Break Enchantment and Dismissal are told by the GM.")),
        },
        // Greater Restoration on the touched member of the party: one of Petrified, Charmed, a curse, a Hit Point maximum reduction, an Exhaustion level.
        new("greater-restoration")
        {
            TargetsAlly = true,
            Check = (fight, who, spell) => Fight.GreaterRestorationEffect(who) is not null ? null
                : LocalizedText.Create(l => l.Pick($"{who.Name[l]} n’a aucun effet que {spell.Name[l]} puisse retirer.", $"{who.Name[l]} has no effect {spell.Name[l]} can remove.")),
            Cast = (fight, cast) => fight.GreaterRestoration(cast),
        },
        new("summon-dragon") { Cast = (fight, cast) => fight.SummonDragon(cast) },
        new("animate-objects") { Cast = (fight, cast) => fight.AnimateObjects(cast) },
        new("hunters-mark")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                foreach (var enemy in fight.Enemies)
                    enemy.Marked = false;
                var target = cast.Target!;
                target.Marked = true;
                target.ConcentrationBy = cast.Caster.Id;
                fight.Say(cast.Line(l => l.Pick($"+1d6 dégâts de force quand vous touchez {target.Name[l]} (Concentration) ; si la cible tombe, la marque se déplace par une action Bonus.",
                    $"+1d6 Force damage when you hit {target.Name[l]} (Concentration); if the target drops, the mark moves as a Bonus Action.")));
            },
        },
        new("light")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("un objet du personnage diffuse une Lumière vive sur 6 m et une Lumière faible sur 6 m de plus (1 heure).",
                "an object of the character sheds Bright Light in a 20-foot radius and Dim Light for an additional 20 feet (1 hour).")),
        },
        new("blur") { Cast = (fight, cast) => fight.Say(cast.Line("les créatures ont le Désavantage aux jets d’attaque contre vous (Concentration).", "creatures have Disadvantage on attack rolls against you (Concentration).")) },
        new("hex")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                foreach (var enemy in fight.Enemies)
                    enemy.Hexed = false;
                var target = cast.Target!;
                target.Hexed = true;
                target.ConcentrationBy = cast.Caster.Id;
                fight.Say(cast.Line(l => l.Pick($"+1d6 dégâts nécrotiques quand vous touchez {target.Name[l]} (Concentration) ; si la cible tombe, le maléfice se déplace par une action Bonus.",
                    $"+1d6 Necrotic damage when you hit {target.Name[l]} (Concentration); if the target drops, the hex moves as a Bonus Action.")));
            },
        },
        new("barkskin") { Cast = (fight, cast) => fight.Say(cast.Line("la CA ne peut pas être inférieure à 17 (1 heure).", "the AC can’t be lower than 17 (1 hour).")) },
        new("longstrider")
        {
            Cast = (fight, cast) =>
            {
                cast.Caster.MovementLeft += 10;
                fight.Say(cast.Line($"Vitesse +{RulesText.Distance(10, Language.French)} (1 heure).", $"Speed +{RulesText.Distance(10, Language.English)} (1 hour)."));
            },
        },
        new("pass-without-trace") { Cast = (fight, cast) => fight.Say(cast.Line("+10 aux tests de Dextérité (Discrétion) (Concentration).", "+10 to Dexterity (Stealth) checks (Concentration).")) },
        new("dragons-breath")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("par l’action Magie à chaque tour, un cône de 4,50 m : JS de Dextérité, 3d6 dégâts (Concentration).",
                "as a Magic action each turn, a 15-foot Cone: Dexterity save, 3d6 damage (Concentration).")),
        },
        new("divine-favor") { Cast = (fight, cast) => fight.Say(cast.Line("+1d4 dégâts radiants aux attaques avec une arme qui touchent (1 minute).", "+1d4 Radiant damage on weapon hits (1 minute).")) },
        new("heroism")
        {
            Cast = (fight, cast) =>
            {
                fight.Say(cast.Line("immunité contre l’état Effrayé et des points de vie temporaires au début de chaque tour (Concentration).",
                    "immune to the Frightened condition and Temporary Hit Points at the start of each turn (Concentration)."));
                fight.Heroism(cast.Caster);
            },
        },
        new("protection-from-evil-and-good")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Aberrations, Célestes, Élémentaires, Fées, Fiélons et Morts-vivants ont le Désavantage aux attaques contre vous (Concentration).",
                "Aberrations, Celestials, Elementals, Fey, Fiends and Undead have Disadvantage on attacks against you (Concentration).")),
        },
        // Enlarge/Reduce: the "enlarge" effect on the caster or a willing member of the party (CharacterStats.EnlargedBy); "reduce" is told by the GM.
        new("enlarge-reduce")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("agrandissement : une catégorie de taille de plus, Avantage aux tests et jets de sauvegarde de Force, +1d4 dégâts avec les armes et à mains nues (Concentration, 1 minute).",
                "enlarge: one size category larger, Advantage on Strength checks and saving throws, +1d4 damage with weapons and Unarmed Strikes (Concentration, 1 minute).")),
        },
        // Fly: a Fly Speed of 60 feet on the caster or a willing member of the party (CharacterStats.FlySpeed, read by Fight.Speed).
        new(Magic.Spellcasting.FlyEffect)
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Vitesse de vol de 18 m, vol stationnaire (Concentration, 10 minutes).", "Fly Speed of 60 feet, can hover (Concentration, 10 minutes).")),
        },
        // Fog Cloud: Heavily Obscured squares, on a map only (zones have no sight).
        new("fog-cloud")
        {
            Offered = fight => fight.Grid is not null,
            Cast = (fight, cast) =>
            {
                var shape = cast.Spell.Effect!.Shape!.Upcast(cast.Plan.ExtraLevels);
                fight.AddLingering(new LingeringArea(CombatRange.Near, Ability.Constitution, 0, null, cast.Spell.Name, SpellId: cast.Spell.Id, Concentration: true)
                {
                    Squares = Written(fight.AreaSquares(cast.Caster, shape, cast.Placed?.Aim ?? fight.Grid!.At(cast.Caster))), OwnerId = cast.Caster.Id, Obscures = true,
                });
            },
        },
        // See Invisibility: the caster's attacks ignore an Invisible target's condition, and an Invisible attacker gains nothing against them (Fight.SeesInvisible).
        new(Magic.Spellcasting.SeeInvisibilityEffect)
        {
            Cast = (fight, cast) => fight.Say(cast.Line("vous voyez les créatures et objets Invisibles comme s’ils étaient visibles (1 heure).",
                "you see Invisible creatures and objects as if they were visible (1 hour).")),
        },
        new("magic-weapon") { Cast = (fight, cast) => fight.Say(cast.Line("+1 aux jets d’attaque et de dégâts avec vos armes (1 heure).", "+1 to attack and damage rolls with your weapons (1 hour).")) },
        new("spirit-guardians")
        {
            Cast = (fight, cast) =>
            {
                fight.Say(cast.Line("des esprits protecteurs entourent le personnage (Émanation de 4,50 m, Concentration) : un adversaire au contact effectue un jet de sauvegarde de Sagesse quand il y entre ou y termine son tour (3d8 dégâts radiants, la moitié en cas de réussite).",
                    "protective spirits surround the character (15-foot Emanation, Concentration): an enemy in melee makes a Wisdom saving throw when it enters or ends its turn there (3d8 Radiant damage, half on a success)."));
                foreach (var enemy in fight.Enemies.Where(e => !e.Dead && fight.InEmanation(fight.Actor, e, SpiritGuardiansFeet)).ToList())
                    fight.SpiritGuardians(enemy);
            },
        },
        new("haste")
        {
            // Haste doubles the Speed: the movement of this turn too.
            Started = (fight, pc) => pc.MovementLeft += fight.Speed(pc) / 2,
            Ended = (_, pc) =>
            {
                if (!pc.Dead)
                    pc.Lethargic = true;
            },
            Cast = (fight, cast) => fight.Say(cast.Line(l => l.Pick(
                $"Vitesse doublée, CA {cast.Caster.ArmorClass + 2}, Avantage aux JS de Dextérité, une action de plus à chaque tour (une attaque d’arme, Pointe ou Désengagement) ; léthargie à la fin du sort (Concentration).",
                $"Speed doubled, AC {cast.Caster.ArmorClass + 2}, Advantage on Dexterity saves, one more action each turn (one weapon attack, Dash or Disengage); lethargy when the spell ends (Concentration)."))),
        },
        new("misty-step")
        {
            Check = (fight, _, _) => fight.Grid is null && fight.Enemies.Where(e => !e.Dead).All(e => fight.DistanceTo(e) >= Far)
                ? new LocalizedText("Tous les adversaires sont déjà loin.", "Every enemy is already far away.") : null,
            // A 30-foot teleport: farther from every enemy, without Opportunity Attacks.
            Cast = (fight, cast) =>
            {
                if (fight.Teleport(fight.Actor, 30))
                    return;
                foreach (var enemy in fight.Enemies.Where(e => !e.Dead))
                    fight.Field.Push(fight.Actor, enemy);
                fight.Say(cast.Line($"téléportation à {RulesText.Distance(30, Language.French)}, plus loin de chaque adversaire (sans attaque d’Opportunité).",
                    $"teleport up to {RulesText.Distance(30, Language.English)}, farther from every enemy (no Opportunity Attacks)."));
            },
        },
        new("command")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                foreach (var t in fight.WithExtraTargets(cast.Plan, cast.Target!))
                {
                    var result = fight.RollSave(t, Ability.Wisdom, cast.Dc, null, magical: true);
                    fight.Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Wisdom))[l]));
                    if (result.Success != true)
                    {
                        t.SkipTurn = true;
                        fight.Say(LocalizedText.Create(l => l.Pick($"  « Halte ! » : {t.Name[l]} ne fera rien à son prochain tour.", $"  \"Halt!\": {t.Name[l]} will do nothing on its next turn.")));
                    }
                }
            },
        },
        new("sleep")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                foreach (var t in cast.Caught ?? fight.Enemies.Where(e => !e.Dead && fight.Together(e, cast.Target!)).ToList())
                {
                    if (t.Monster?.ExhaustionImmunity == true)
                    {
                        fight.Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} ne dort pas (immunisé contre l’Épuisement).", $"  {t.Name[l]} does not sleep (immune to Exhaustion).")));
                        continue;
                    }
                    var result = fight.RollSave(t, Ability.Wisdom, cast.Dc, null, magical: true);
                    fight.Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Wisdom))[l]));
                    if (result.Success != true)
                    {
                        fight.Inflict(t, Condition.Incapacitated, cast.Spell.Name);
                        t.ConcentrationBy = cast.Caster.Id;
                        t.SleepStage = 1;
                        t.SleepDc = cast.Dc;
                    }
                }
            },
        },
    }.Concat(Level4Specials).Concat(Level6Specials).Concat(Level7Specials).Concat(Level8Specials).Concat(Level9Specials).Concat(ResurrectionSpecials).ToDictionary(s => s.Id);

    /// <summary>The special effect ids that have a handler.</summary>
    public static IReadOnlyCollection<string> SpecialSpellIds => [.. SpecialSpells.Keys];

    /// <summary>The handler of <paramref name="spell"/>'s special effect; null for a spell with another effect (or an id without handler).</summary>
    internal static SpecialSpell? SpecialOf(SpellDefinition spell) =>
        spell.Effect is SpellSpecialEffect special && SpecialSpells.TryGetValue(special.Id, out var handler) ? handler : null;
}
