using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>The cover a fight's place offers (SRD "Cover"): creatures out of melee benefit from it against ranged attacks.</summary>
public enum FightCover
{
    None,
    /// <summary>Half Cover (« Abri partiel ») : +2 to AC and Dexterity saving throws.</summary>
    Half,
    /// <summary>Three-Quarters Cover (« Abri supérieur ») : +5 to AC and Dexterity saving throws; one can hide behind it.</summary>
    ThreeQuarters,
    /// <summary>
    /// Total Cover (« Abri total ») : can't be targeted directly by an attack or a spell from out of melee (a wall with a
    /// door, a ruin to dodge around). Zones: an area still reaches them, with +5 to Dexterity saving throws.
    /// </summary>
    Total,
}

/// <summary>
/// The actions every creature has besides attacking (SRD 5.2.1): the Grapple and Shove options of the Unarmed Strike (and
/// the Grappler feat), Help, Hide (and the enemies' Search), Influence, Knocking Out a Creature, and cover. Zones: a
/// creature pushed 5 feet away leaves reach (melee → near); a grappled enemy is dragged along when the party retreats.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The cover the place offers to creatures out of melee of their attacker.</summary>
    public FightCover Cover { get; private init; }

    /// <summary>Bonus to AC and Dexterity saving throws given by a degree of cover.</summary>
    public static int CoverBonus(FightCover cover) => cover switch
    {
        FightCover.Half => 2,
        FightCover.ThreeQuarters or FightCover.Total => 5,
        _ => 0,
    };

    /// <summary>Official name of a degree of cover ("Abri partiel" / "Half Cover").</summary>
    public static LocalizedText CoverName(FightCover cover) => cover switch
    {
        FightCover.Half => new("Abri partiel", "Half Cover"),
        FightCover.ThreeQuarters => new("Abri supérieur", "Three-Quarters Cover"),
        FightCover.Total => new("Abri total", "Total Cover"),
        _ => new("aucun abri", "no cover"),
    };

    /// <summary>The cover of a target against an attack or effect coming from out of melee (none in melee).</summary>
    private int CoverAgainst(int feet) => feet <= Reach ? 0 : CoverBonus(Cover);

    /// <summary>Total Cover hides <paramref name="target"/> from a direct attack or spell coming from out of melee.</summary>
    internal LocalizedText? BehindTotalCover(Combatant target, int feet, Combatant? from = null) => Grid is not null
        ? Grid.Sees(from ?? Actor, target) ? null
            : LocalizedText.Create(l => l.Pick($"{target.Name[l]} est hors de vue de {(from ?? Actor).Name[l]}.", $"{target.Name[l]} is out of sight of {(from ?? Actor).Name[l]}."))
        : Cover == FightCover.Total && feet > Reach
        ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} est derrière un Abri total : on ne peut le viser qu’au contact.",
            $"{target.Name[l]} is behind Total Cover: it can only be targeted in melee."))
        : null;

    private void SayCover()
    {
        if (Cover == FightCover.None)
            return;
        var name = CoverName(Cover);
        int bonus = CoverBonus(Cover);
        if (Cover == FightCover.Total)
        {
            Say(LocalizedText.Create(l => l.Pick(
                $"Abris : {name[l]} pour qui n’est pas au contact de son assaillant (on ne peut le viser ni d’une attaque ni d’un sort ; +{bonus} aux jets de sauvegarde de Dextérité contre une zone).",
                $"Cover: {name[l]} for whoever is not in melee with their attacker (they can't be targeted by an attack or a spell; +{bonus} to Dexterity saving throws against an area).")));
            return;
        }
        Say(LocalizedText.Create(l => l.Pick(
            $"Abris : {name[l]} pour qui n’est pas au contact de son assaillant (+{bonus} à la CA contre les attaques à distance et aux jets de sauvegarde de Dextérité).",
            $"Cover: {name[l]} for whoever is not in melee with their attacker (+{bonus} to AC against ranged attacks and to Dexterity saving throws).")));
    }

    // ───────────── Grapple and Shove (Unarmed Strike) ─────────────

    /// <summary>
    /// DC of the Grapple and Shove options of a party character's Unarmed Strike: 8 + Strength modifier + Proficiency Bonus
    /// (a Monk under Martial Arts may use Dexterity).
    /// </summary>
    public int ManeuverDc(Combatant c)
    {
        var stats = StatsOf(c);
        int ability = stats.AbilityModifier(Ability.Strength);
        if (stats.MartialArtsActive)
            ability = Math.Max(ability, stats.AbilityModifier(Ability.Dexterity));
        return 8 + ability + stats.ProficiencyBonus;
    }

    /// <summary>The enemy a party character grapples, or null.</summary>
    public Combatant? GrappledByOf(Combatant c) => Enemies.FirstOrDefault(e => !e.Dead && e.GrappledBy == c.Id);

    /// <summary>Null when the current party character can use the Grapple (or Shove) option of its Unarmed Strike on <paramref name="targetId"/>.</summary>
    public LocalizedText? CanGrapple(string targetId) => Try(() => CheckManeuver(Find(targetId), grapple: true, prone: false));

    /// <param name="prone">Shove: knocking Prone rather than pushing away.</param>
    public LocalizedText? CanShove(string targetId, bool prone) => Try(() => CheckManeuver(Find(targetId), grapple: false, prone));

    private void CheckManeuver(Combatant target, bool grapple, bool prone)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (c.AttacksLeft == 0 && c.ActionUsed && !CanUseHasteAction)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (!InMelee(target))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est hors d’allonge : approchez-vous d’abord.", $"{target.Name[l]} is out of reach: move closer first.")));
        if (Size(target) > Size(c) + 1)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est trop grand (plus d’une catégorie de taille au-dessus).", $"{target.Name[l]} is too big (more than one size larger).")));
        if (grapple)
        {
            if (c.WildShapeForm is not null)
                throw new LocalizedException("Pas de Lutte sous une Forme sauvage.", "No grappling in a Wild Shape.");
            if (GrappledByOf(c) is { } held)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} agrippe déjà {held.Name[l]} (lâcher d’abord).", $"{c.Name[l]} already grapples {held.Name[l]} (release first).")));
            if (Equipment.FreeHands(c.Sheet, _catalog) == 0)
                throw new LocalizedException("La Lutte demande une main libre.", "Grappling requires a free hand.");
            if (target.GrappledBy is not null)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est déjà Agrippé.", $"{target.Name[l]} is already Grappled.")));
            if (ImmuneTo(target, Condition.Grappled))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} ne peut pas être Agrippé.", $"{target.Name[l]} can’t be Grappled.")));
        }
        else if (prone)
        {
            if (target.Conditions.Has(Condition.Prone))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est déjà À terre.", $"{target.Name[l]} is already Prone.")));
            if (ImmuneTo(target, Condition.Prone))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} ne peut pas être mis À terre.", $"{target.Name[l]} can’t be knocked Prone.")));
        }
    }

    /// <summary>One attack of the Attack action (starting it if needed; Haste's action gives one).</summary>
    private void SpendAttack(Combatant c)
    {
        if (c.AttacksLeft == 0)
        {
            if (c.ActionUsed && CanUseHasteAction)
            {
                c.HasteActionUsed = true;
                c.AttacksLeft = 1;
            }
            else
            {
                c.ActionUsed = true;
                c.AttacksLeft = Stats().AttacksPerAction;
            }
        }
        c.AttacksLeft--;
        c.AttackManipulations++;
    }

    /// <summary>
    /// Unarmed Strike, Grapple option (in place of one attack of the Attack action): the target makes a Strength or Dexterity
    /// saving throw (its better one) against <see cref="ManeuverDc"/>, or has the Grappled condition (Speed 0, Disadvantage on
    /// attacks against others than the grappler). A free hand is needed, one creature at a time.
    /// </summary>
    public void Grapple(string targetId)
    {
        var target = Find(targetId);
        CheckManeuver(target, grapple: true, prone: false);
        var c = Current;
        SpendAttack(c);
        EndHiding(c, new("lutte", "grapple"));
        TryGrapple(c, target, new("Lutte", "Grapple"));
        CheckOutcome();
    }

    /// <summary>The grapple's saving throw; true when the target is now Grappled by <paramref name="c"/>.</summary>
    private bool TryGrapple(Combatant c, Combatant target, LocalizedText source)
    {
        int dc = ManeuverDc(c);
        var ability = BetterSave(target, Ability.Strength, Ability.Dexterity);
        var save = RollSave(target, ability, dc, Condition.Grappled);
        Say(LocalizedText.Create(l => $"{c.Name[l]} → {target.Name[l]}, {source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, ability))[l]}"));
        if (save.Success == true)
            return false;
        target.GrappledBy = c.Id;
        target.GrappleDc = dc;
        target.MovementLeft = 0;
        Inflict(target, Condition.Grappled, source);
        return true;
    }

    /// <summary>
    /// Unarmed Strike, Shove option (in place of one attack): Strength or Dexterity saving throw against
    /// <see cref="ManeuverDc"/>, or the target is knocked Prone (<paramref name="prone"/>) or pushed 5 feet away, out of reach.
    /// </summary>
    public void Shove(string targetId, bool prone)
    {
        var target = Find(targetId);
        CheckManeuver(target, grapple: false, prone);
        var c = Current;
        SpendAttack(c);
        EndHiding(c, new("bousculade", "shove"));
        int dc = ManeuverDc(c);
        var ability = BetterSave(target, Ability.Strength, Ability.Dexterity);
        var save = RollSave(target, ability, dc, prone ? Condition.Prone : null);
        var name = new LocalizedText("Bousculade", "Shove");
        Say(LocalizedText.Create(l => $"{c.Name[l]} → {target.Name[l]}, {name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, ability))[l]}"));
        if (save.Success != true)
        {
            if (prone)
                Inflict(target, Condition.Prone, name);
            else
            {
                var pushed = Push(target, 5);
                Say(LocalizedText.Create(l => $"{pushed[l]}."));
            }
        }
        CheckOutcome();
    }

    /// <summary>The current party character lets go of the creature it grapples (no action).</summary>
    public void Release()
    {
        EnsureNotOver();
        var c = Current;
        var held = GrappledByOf(c) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} n’agrippe personne.", $"{c.Name[l]} grapples no one.")));
        EndGrapple(held, new("lâché", "released"));
    }

    private void EndGrapple(Combatant target, LocalizedText why)
    {
        var hold = HoldOf(target);
        target.GrappledBy = null;
        target.GrappleDc = 0;
        target.GrappleEscapeDisadvantage = false;
        if (target.Dead)
            return;
        target.Conditions = target.Conditions.Without(Condition.Grappled);
        foreach (var condition in hold?.While ?? [])
            target.Conditions = target.Conditions.Without(condition);
        // Free again during its own turn: the Speed it could not use comes back.
        if (target == Current && !IsOver)
            target.MovementLeft = Math.Max(target.MovementLeft, Speed(target));
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus Agrippé ({why[l]}).", $"  {target.Name[l]} is no longer Grappled ({why[l]}).")));
    }

    /// <summary>
    /// Grapples end when the grappler is down or Incapacitated, or the grappled creature is out of reach (pushed, or its
    /// grappling monster moved away).
    /// </summary>
    private void CheckGrapples()
    {
        foreach (var held in _order.Where(e => e.GrappledBy is not null).ToList())
        {
            var grappler = _order.FirstOrDefault(c => c.Id == held.GrappledBy);
            if (held.Dead)
                EndGrapple(held, LocalizedText.Empty);
            else if (grappler is null || grappler.IsDown || grappler.Incapacitated)
                EndGrapple(held, new("l’agrippeur est Neutralisé", "the grappler is Incapacitated"));
            else if (Distance(held, grappler) > GrappleReach(grappler))
                EndGrapple(held, new("hors d’allonge", "out of reach"));
        }
    }

    /// <summary>How far a grappler holds what it grapples: 5 feet, or the reach of a monster's grappling attack (the roper's Tentacle, 60 feet).</summary>
    private static int GrappleReach(Combatant grappler) =>
        Math.Max(5, grappler.IsPlayer ? 5 : grappler.Monster?.Attacks.Where(a => a.Grapple is not null && a.IsMelee).Select(a => a.Reach).DefaultIfEmpty(5).Max() ?? 5);

    /// <summary>Whether a monster made all the attacks of <paramref name="option"/>'s kind its Multiattack allows this turn.</summary>
    internal static bool AttackSpent(Combatant monster, AttackOption option) =>
        monster.Monster?.Traits.OfType<MultiattackTrait>().FirstOrDefault() is { } multiattack && multiattack.Limits.TryGetValue(option.Id, out int limit)
        && monster.AttacksMade.Count(id => id == option.Id) >= limit;

    /// <summary>
    /// Reel (the roper), after its first attacks: each member of the party's side it grapples farther than 5 feet is pulled
    /// toward it (forced movement: no Opportunity Attack). A companion or an ally steps out of the party toward it; the hero, who
    /// leads the party, is pulled with it. Returns whether it reeled.
    /// </summary>
    /// <param name="early">Before <see cref="ReelTrait.After"/> attacks: the monster has nothing else to strike in reach.</param>
    internal bool Reel(Combatant monster, bool early = false)
    {
        if (monster.Monster?.Traits.OfType<ReelTrait>().FirstOrDefault() is not { } reel || monster.Incapacitated || !monster.ActionUsed
            || (!early && monster.AttacksMade.Count < reel.After))
            return false;
        var held = PartySide.Where(p => p.GrappledBy == monster.Id && !p.Dead && !InMelee(p, monster)).ToList();
        if (held.Count == 0)
            return false;
        foreach (var p in held)
        {
            int steps = Math.Max(1, reel.Feet / 30);
            for (int i = 0; i < steps && !InMelee(p, monster); i++)
                Field.StepToward(p, monster);
            var distance = Field.Describe(p, monster);
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} — {reel.Name[l]} : {p.Name[l]} est tiré vers lui ({distance[l]}).",
                $"{monster.Name[l]} — {reel.Name[l]}: {p.Name[l]} is pulled toward it ({distance[l]}).")));
        }
        return true;
    }

    /// <summary>
    /// The grapple of the monster holding <paramref name="target"/> when it does more than grapple (conditions until it ends,
    /// damage at the start of the target's turns), or null.
    /// </summary>
    private MonsterGrapple? HoldOf(Combatant target) => HoldingAction(target)?.Grapple;

    /// <summary>The grapple of <see cref="HoldOf"/> with the name of the attack or action it comes from.</summary>
    private (MonsterGrapple Grapple, LocalizedText Name)? HoldingAction(Combatant target) =>
        target.GrappledBy is { } id && _order.FirstOrDefault(c => c.Id == id)?.Monster is { } monster
            ? monster.Attacks.Select(a => (a.Grapple, a.Name)).Concat(monster.SaveAttacks.Select(a => (a.Grapple, a.Name)))
                .Where(g => g.Grapple is not null && (g.Grapple.While.Count > 0 || g.Grapple.TurnDamage is not null))
                .Select(g => ((MonsterGrapple, LocalizedText)?)(g.Grapple!, g.Name)).FirstOrDefault()
            : null;

    /// <summary>
    /// The start of <paramref name="c"/>'s turn: the damage of the grapple holding it (the shambling mound's Engulf), or of the
    /// grapples it holds that burn on its own turns (the gelatinous cube's Engulf).
    /// </summary>
    private void HoldDamage(Combatant c)
    {
        if (HoldOf(c) is { TurnDamage: { } dice, TurnDamageType: { } type, OnHolderTurn: false } && !c.Dead && !IsOver)
            Burn(Find(c.GrappledBy!), c, dice, type);
        foreach (var held in _order.Where(o => o.GrappledBy == c.Id && !o.Dead).ToList())
            if (HoldOf(held) is { TurnDamage: { } heldDice, TurnDamageType: { } heldType, OnHolderTurn: true } && !IsOver)
                Burn(c, held, heldDice, heldType);
        CheckOutcome();

        void Burn(Combatant grappler, Combatant victim, string damage, DamageType kind)
        {
            var name = HoldingAction(victim)!.Value.Name;
            Say(LocalizedText.Create(l => $"{grappler.Name[l]} — {name[l]}{l.Pick(" : ", ": ")}{victim.Name[l]}."));
            var (value, text) = RollDamage(DiceExpression.Parse(damage), critical: false, greatWeapon: false);
            Damage(grappler, MonsterActionSource("hold", grappler.Name, kind, null), victim, value, kind, critical: false, LocalizedText.Invariant(text));
        }
    }

    /// <summary>The monster grappling a member of the party's side (a character or an ally), or null.</summary>
    public Combatant? GrapplerOf(Combatant member) =>
        member.OnPartySide && member.GrappledBy is { } id ? _order.FirstOrDefault(c => c.Id == id && c.IsEnemy) : null;

    /// <summary>
    /// A monster's attack that grapples (the giant frog's Bite) hit a member of the party's side in melee (a character or an
    /// ally): a target small enough has the Grappled condition (escape DC of the stat block), unless the monster already holds
    /// as many creatures as it can.
    /// </summary>
    private void MonsterGrapple(Combatant monster, AttackOption option, Combatant target)
    {
        if (option.Grapple is not { } grapple || !option.Melee || !monster.IsEnemy || !target.OnPartySide || target.IsDown
            || target.GrappledBy is not null || target.SwallowedBy is not null || Size(target) > grapple.MaxSize || PartySide.Count(p => p.GrappledBy == monster.Id) >= grapple.Limit)
            return;
        target.GrappledBy = monster.Id;
        target.GrappleDc = grapple.EscapeDc;
        target.GrappleEscapeDisadvantage = grapple.EscapeDisadvantage;
        target.MovementLeft = 0;
        target.Conditions = target.Conditions.With(Condition.Grappled);
        Say(LocalizedText.Create(l => l.Pick(
            $"{target.Name[l]} subit l’état Agrippé ({option.Name[l]} de {monster.Name[l]}, évasion DD {grapple.EscapeDc}) : Vitesse 0, Désavantage aux attaques contre un autre que {monster.Name[l]}.",
            $"{target.Name[l]} has the Grappled condition ({monster.Name[l]}’s {option.Name[l]}, escape DC {grapple.EscapeDc}): Speed 0, Disadvantage on attacks against anyone but {monster.Name[l]}.")));
        var also = grapple.While.Where(c => !target.Conditions.Has(c)).ToList();
        foreach (var condition in also)
            target.Conditions = target.Conditions.With(condition);
        if (also.Count > 0 || grapple.TurnDamage is not null)
            Say(LocalizedText.Create(l => l.Pick("  Tant que dure l’empoignade : ", "  Until the grapple ends: ")
                + string.Join(", ", also.Select(c => RulesText.Name(c)[l]))
                + (grapple.TurnDamage is { } dice && grapple.TurnDamageType is { } type
                    ? (also.Count > 0 ? l.Pick(" ; ", "; ") : "") + (grapple.OnHolderTurn
                        ? l.Pick($"{dice} dégâts {RulesText.Of(RulesText.Name(type)[l].ToLowerInvariant())} au début de chacun des tours de {monster.Name[l]}", $"{dice} {RulesText.Name(type)[l]} damage at the start of each of {monster.Name[l]}’s turns")
                        : l.Pick($"{dice} dégâts {RulesText.Of(RulesText.Name(type)[l].ToLowerInvariant())} au début de chacun de ses tours", $"{dice} {RulesText.Name(type)[l]} damage at the start of each of its turns"))
                    : "") + "."));
    }

    /// <summary>Null when the current party character can try to escape the grapple holding them (action).</summary>
    public LocalizedText? CanEscape() => Try(() => CheckEscape());

    private Combatant CheckEscape()
    {
        EnsureCanAct();
        var c = Current;
        var grappler = GrapplerOf(c) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} n’est pas Agrippé.", $"{c.Name[l]} is not Grappled.")));
        if (FreedomOfMovement(c) is not null)
            return c.MovementLeft >= FreedomEscapeFeet ? grappler
                : throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Il faut {RulesText.Distance(FreedomEscapeFeet, l)} de déplacement pour se libérer.", $"It takes {RulesText.Distance(FreedomEscapeFeet, l)} of movement to break free.")));
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        return grappler;
    }

    /// <summary>The skill a party character escapes a grapple with: the better of Athletics and Acrobatics.</summary>
    public Skill EscapeSkill(Combatant c)
    {
        var creature = CreatureOf(c);
        int Modifier(Skill skill) => creature.BuildTest(D20TestSpec.Check(skill)).TotalModifier;
        return Modifier(Skill.Acrobatics) > Modifier(Skill.Athletics) ? Skill.Acrobatics : Skill.Athletics;
    }

    /// <summary>
    /// Escaping a grapple (an action): a Strength (Athletics) or Dexterity (Acrobatics) check against the escape DC; on a
    /// success the Grappled condition ends.
    /// </summary>
    public void Escape()
    {
        var grappler = CheckEscape();
        var c = Current;
        if (FreedomOfMovement(c) is { } free)
        {
            FreeFromGrapple(c, free);
            return;
        }
        UseAction();
        var skill = EscapeSkill(c);
        // Against the Grappled condition: Powerful Build gives Advantage.
        var setup = CreatureOf(c).BuildTest(D20TestSpec.Check(skill, c.GrappleDc) with { Against = Condition.Grappled });
        AddWeakness(setup, c, skill == Skill.Athletics ? Ability.Strength : Ability.Dexterity);
        AddEscapeDisadvantage(setup, c);
        var result = D20TestResolver.Resolve(setup, _random);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} tente d’échapper à {grappler.Name[l]} : ", $"{c.Name[l]} tries to escape {grappler.Name[l]}: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(skill)[lang]}"))[l]));
        if (result.Success == true)
            EndGrapple(c, new("s’est libéré", "broke free"));
    }

    /// <summary>Feet of movement a creature with Freedom of Movement spends to end the Grappled condition.</summary>
    private const int FreedomEscapeFeet = 5;

    /// <summary>What gives a party character the effect of Freedom of Movement (Oil of Slipperiness), or null.</summary>
    internal LocalizedText? FreedomOfMovement(Combatant c) => c.IsPlayer ? StatsOf(c).FreedomOfMovementSource : null;

    /// <summary>Freedom of Movement: 5 feet of movement end the Grappled condition, without a check nor an action.</summary>
    private void FreeFromGrapple(Combatant c, LocalizedText source)
    {
        var grappler = GrapplerOf(c)!;
        c.MovementLeft -= FreedomEscapeFeet;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} glisse hors de la prise de {grappler.Name[l]} ({source[l]}, {RulesText.Distance(FreedomEscapeFeet, l)} de déplacement).",
            $"{c.Name[l]} slips out of {grappler.Name[l]}’s grasp ({source[l]}, {RulesText.Distance(FreedomEscapeFeet, l)} of movement).")));
        EndGrapple(c, new("liberté de mouvement", "freedom of movement"));
    }

    /// <summary>"Ability checks made to escape this grapple have Disadvantage" (the mimic's Pseudopod and Adhesive).</summary>
    private void AddEscapeDisadvantage(D20TestSetup setup, Combatant held)
    {
        if (held.GrappleEscapeDisadvantage && Find(held.GrappledBy!) is { } grappler)
            setup.AddAdvantage(LocalizedText.Create(l => l.Pick($"prise de {grappler.Name[l]}", $"{grappler.Name[l]}’s hold")), RollMode.Disadvantage);
    }

    /// <summary>A member of the party's side held by a monster keeps the party from moving away: the hero won't leave them behind.</summary>
    private void EnsurePartyFree()
    {
        if (PartySide.FirstOrDefault(p => p.SwallowedBy is not null && !p.Dead) is { } swallowed)
        {
            var swallower = Find(swallowed.SwallowedBy!);
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{swallowed.Name[l]} est englouti par {swallower.Name[l]} : le groupe ne peut pas s’éloigner avant que {swallower.Name[l]} tombe.",
                $"{swallowed.Name[l]} is swallowed by {swallower.Name[l]}: the party can't move away until {swallower.Name[l]} falls.")));
        }
        if (PartySide.FirstOrDefault(p => !p.IsDown && GrapplerOf(p) is not null) is { } held)
        {
            var grappler = GrapplerOf(held)!;
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{held.Name[l]} est Agrippé par {grappler.Name[l]} : le groupe ne peut pas s’éloigner avant qu’il se libère (action Évasion) ou que {grappler.Name[l]} tombe.",
                $"{held.Name[l]} is Grappled by {grappler.Name[l]}: the party can't move away until they escape or {grappler.Name[l]} falls.")));
        }
    }

    /// <summary>Whether the party drags <paramref name="enemy"/> along when it retreats (grappled by one of them).</summary>
    private bool Dragged(Combatant enemy) => enemy.GrappledBy is { } by && !enemy.Dead && Party.Any(p => p.Id == by && !p.IsDown);

    /// <summary>Retreating while dragging a grappled creature costs twice the movement (not with Fast Wrestler, up to the grappler's size).</summary>
    private bool DragCostsDouble(Combatant c) =>
        GrappledByOf(c) is { } held && !(StatsOf(c).GrapplerSource is not null && Size(held) <= Size(c));

    /// <summary>
    /// A grappled monster with no melee attack (or fleeing) spends its action on a Strength (Athletics) or Dexterity
    /// (Acrobatics) check against the escape DC. Returns whether it acted.
    /// </summary>
    private bool EscapeGrapple(Combatant monster)
    {
        if (monster.GrappledBy is null || monster.Dead || (AttacksOf(monster).Any(o => o.Melee) && !monster.Fleeing))
            return false;
        var skill = monster.Monster!.SkillModifier(Skill.Acrobatics) > monster.Monster.SkillModifier(Skill.Athletics) ? Skill.Acrobatics : Skill.Athletics;
        var setup = CreatureTest(monster, D20TestSpec.Check(skill, monster.GrappleDc));
        AddEscapeDisadvantage(setup, monster);
        var result = D20TestResolver.Resolve(setup, _random);
        monster.ActionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} tente de se libérer : ", $"{monster.Name[l]} tries to break free: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{monster.Name[lang]}, {RulesText.Name(skill)[lang]}"))[l]));
        if (result.Success == true)
            EndGrapple(monster, new("s’est libéré", "broke free"));
        return true;
    }

    /// <summary>A creature's better saving throw among two abilities (it chooses).</summary>
    private Ability BetterSave(Combatant c, Ability first, Ability second)
    {
        var creature = CreatureOf(c);
        return creature.SavingThrowModifier(second) > creature.SavingThrowModifier(first) ? second : first;
    }

    /// <summary>
    /// Grappler's Punch and Grab: once per turn, an Unarmed Strike that hits as part of the Attack action may also grapple the
    /// target (applied when the attacker has a free hand and grapples no one).
    /// </summary>
    private void PunchAndGrab(Combatant c, AttackOption option, Combatant target, bool hit)
    {
        if (!hit || !c.IsPlayer || option.Id != AttackOptions.UnarmedStrikeId || target.Dead || c.IsDown || IsOver
            || c.PunchAndGrabTurn == _turnCounter || StatsOf(c).GrapplerSource is not { } grappler
            || target.GrappledBy is not null || GrappledByOf(c) is not null || c.WildShapeForm is not null
            || Equipment.FreeHands(c.Sheet, _catalog) == 0 || Size(target) > Size(c) + 1
            || ImmuneTo(target, Condition.Grappled))
            return;
        c.PunchAndGrabTurn = _turnCounter;
        TryGrapple(c, target, LocalizedText.Create(l => $"{grappler[l]}, " + l.Pick("Frappe et empoignade", "Punch and Grab")));
    }

    // ───────────── Help ─────────────

    /// <summary>Null when the current party character can take the Help action against <paramref name="targetId"/> (an enemy in melee).</summary>
    public LocalizedText? CanHelp(string targetId) => Try(() => CheckHelp(Find(targetId)));

    private void CheckHelp(Combatant target)
    {
        EnsureCanAct();
        if (!Current.IsPlayer || target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (Current.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (!InMelee(target))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} doit être dans un rayon de 1,50 m.", $"{target.Name[l]} must be within 5 feet.")));
    }

    /// <summary>
    /// Help action, assisting an attack roll: the target (an enemy within 5 feet) is distracted — the next attack roll of one
    /// of the helper's allies against it has Advantage, until the start of the helper's next turn.
    /// </summary>
    public void Help(string targetId)
    {
        var target = Find(targetId);
        CheckHelp(target);
        UseAction();
        var c = Current;
        target.HelpedBy = c.Id;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Soutien : {target.Name[l]} est distrait, la prochaine attaque d’un allié contre lui a l’Avantage.",
            $"{c.Name[l]} takes the Help action: {target.Name[l]} is distracted, an ally’s next attack against it has Advantage.")));
    }

    // ───────────── Waking a sleeper ─────────────

    /// <summary>The members of the party's side asleep by the Sleep spell (a monster's) whom the current character could shake awake now.</summary>
    public IReadOnlyList<Combatant> Wakeable => Party.Concat(Allies).Where(p => CanWake(p.Id) is null).ToList();

    /// <summary>Null when the current party character can shake <paramref name="sleeperId"/> out of Sleep (an action, within 5 feet).</summary>
    public LocalizedText? CanWake(string sleeperId) => Try(() => CheckWake(Find(sleeperId)));

    private void CheckWake(Combatant sleeper)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.OnPartySide || !sleeper.OnPartySide || sleeper == c || sleeper.Dead)
            throw new LocalizedException("Cible invalide : un membre du groupe endormi.", "Invalid target: a sleeping member of the party.");
        if (sleeper.SleepStage == 0 && sleeper.PoisonSleep is not { } poison)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{sleeper.Name[l]} n’est pas endormi par un sort, un poison ni un monstre.", $"{sleeper.Name[l]} is not asleep by a spell, a poison nor a monster.")));
        if (sleeper.SleepStage == 0 && Poisons.Find(_catalog, sleeper.PoisonSleep!) is { Use.ShakenAwake: false } deep)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Seuls des dégâts tirent {sleeper.Name[l]} du sommeil de {deep.Item.Name[l]}.",
                $"Only damage wakes {sleeper.Name[l]} from the sleep of {deep.Item.Name[l]}.")));
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (!InMelee(c, sleeper))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{sleeper.Name[l]} doit être dans un rayon de 1,50 m.", $"{sleeper.Name[l]} must be within 5 feet.")));
    }

    /// <summary>Sleep: "the spell ends on a target if someone within 5 feet of it takes an action to shake it out of the spell's effect".</summary>
    public void Wake(string sleeperId)
    {
        var sleeper = Find(sleeperId);
        CheckWake(sleeper);
        UseAction();
        var c = Current;
        if (sleeper.SleepStage == 0)
        {
            Say(sleeper.PoisonSleep == SlumberId
                ? LocalizedText.Create(l => l.Pick($"{c.Name[l]} secoue {sleeper.Name[l]} pour le réveiller (action).", $"{c.Name[l]} shakes {sleeper.Name[l]} awake (action)."))
                : LocalizedText.Create(l => l.Pick($"{c.Name[l]} secoue {sleeper.Name[l]} pour le tirer du sommeil du poison (action).", $"{c.Name[l]} shakes {sleeper.Name[l]} out of the poison's sleep (action).")));
            WakeFromPoison(sleeper);
            return;
        }
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} secoue {sleeper.Name[l]} pour le tirer du sommeil magique (action).", $"{c.Name[l]} shakes {sleeper.Name[l]} out of the magical sleep (action).")));
        WakeUp(sleeper);
    }

    // ───────────── Hide and Search ─────────────

    /// <summary>Null when the current party character can take the Hide action (as a Bonus Action with Cunning Action when <paramref name="bonusAction"/>).</summary>
    public LocalizedText? CanHide(bool bonusAction = false) => Try(() => CheckHide(bonusAction));

    private void CheckHide(bool bonusAction)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new LocalizedException("Seul un personnage du groupe peut se cacher ici.", "Only a party character can hide here.");
        if (c.HideDc > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est déjà caché.", $"{c.Name[l]} is already hidden.")));
        if (bonusAction)
        {
            if (StatsOf(c).CunningActionSource is null)
                throw new LocalizedException("Pas d’aptitude permettant de se cacher par une action Bonus.", "No feature allows hiding as a Bonus Action.");
            if (c.BonusActionUsed)
                throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        }
        else if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        var watchers = Enemies.Where(e => !e.Dead && !e.Incapacitated).ToList();
        bool unseen = watchers.All(e => !CanSee(e, c));
        bool behindCover = Cover is FightCover.ThreeQuarters or FightCover.Total && watchers.All(e => !InMelee(e));
        if (!unseen && !behindCover)
            throw new LocalizedException(
                "Se cacher demande d’être hors de vue de tous les adversaires : dans les Ténèbres où ils ne voient pas, ou derrière un Abri supérieur sans adversaire au contact.",
                "Hiding requires being out of every enemy’s sight: in Darkness they can’t see through, or behind Three-Quarters Cover with no enemy in melee.");
    }

    /// <summary>
    /// Hide action (SRD "Hide"): a DC 15 Dexterity (Stealth) check; on a success the character has the Invisible condition while
    /// hidden, and the check's total is the DC of the enemies' Wisdom (Perception) checks to find them. Hiding ends after an
    /// attack roll, a spell with a Verbal component, or when an enemy finds them (Search, or comes into melee and sees them).
    /// </summary>
    public void Hide(bool bonusAction = false)
    {
        CheckHide(bonusAction);
        var c = Current;
        if (bonusAction)
            c.BonusActionUsed = true;
        else
            UseAction();
        var result = D20TestResolver.Resolve(CreatureOf(c).BuildTest(D20TestSpec.Check(Skill.Stealth, 15)), _random);
        var label = LocalizedText.Create(l => l.Pick($"{c.Name[l]}, Furtivité", $"{c.Name[l]}, Hide")
            + (bonusAction ? $" ({StatsOf(c).CunningActionSource![l]})" : ""));
        Say(D20TestText.Describe(result, label));
        if (result.Success != true)
            return;
        c.HideDc = result.Total;
        c.Conditions = c.Conditions.With(Condition.Invisible);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} est caché (Invisible ; DD {c.HideDc} pour le trouver).", $"  {c.Name[l]} is hidden (Invisible; DC {c.HideDc} to find them).")));
    }

    /// <summary>Whether a party character is hidden from the enemies.</summary>
    public static bool Hidden(Combatant c) => c.HideDc > 0 || Absent(c);

    /// <summary>A hidden character stops being hidden (the Invisible condition ends, unless the Invisibility spell gives it).</summary>
    internal void EndHiding(Combatant c, LocalizedText why)
    {
        if (c.HideDc == 0)
            return;
        c.HideDc = 0;
        if (!MagicallyInvisible(c))
            c.Conditions = c.Conditions.Without(Condition.Invisible);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus caché ({why[l]}).", $"  {c.Name[l]} is no longer hidden ({why[l]}).")));
    }

    /// <summary>An enemy coming into melee with the party finds the hidden characters it can see.</summary>
    private void RevealTo(Combatant enemy)
    {
        foreach (var member in Party.Where(p => p.HideDc > 0 && CanSee(enemy, p)).ToList())
            EndHiding(member, LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} au contact le voit", $"{enemy.Name[l]} in melee sees them")));
    }

    /// <summary>
    /// Search action of a monster that sees no party character to attack: a Wisdom (Perception) check; every hidden character
    /// whose Hide total it reaches is found.
    /// </summary>
    internal void SearchForHidden(Combatant monster)
    {
        monster.ActionUsed = true;
        monster.AttacksLeft = 0;
        var hidden = Party.Where(p => p.HideDc > 0 && !p.IsDown).ToList();
        var setup = CreatureTest(monster, D20TestSpec.Check(Skill.Perception, hidden.Count == 0 ? null : hidden.Min(p => p.HideDc)));
        var result = D20TestResolver.Resolve(setup, _random);
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} entreprend l’action Observation : ", $"{monster.Name[l]} takes the Search action: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{monster.Name[lang]}, {RulesText.Name(Skill.Perception)[lang]}"))[l]));
        foreach (var member in hidden.Where(p => result.Total >= p.HideDc))
            EndHiding(member, LocalizedText.Create(l => l.Pick($"{monster.Name[l]} le repère", $"{monster.Name[l]} finds them")));
    }

    // ───────────── Influence ─────────────

    /// <summary>Skills an Influence check may use (SRD "Influence Checks").</summary>
    public static IReadOnlyList<Skill> InfluenceSkills { get; } = [Skill.Intimidation, Skill.Persuasion, Skill.Deception, Skill.Performance, Skill.AnimalHandling];

    /// <summary>
    /// How an enemy takes being urged to give up the fight: null when hesitant (an ability check decides), else why it is
    /// unwilling. Mindless creatures (Intelligence 3 or less), Undead and Constructs never give up; others only once Bloodied,
    /// or when they are the last of their side standing.
    /// </summary>
    public LocalizedText? UnwillingToYield(Combatant enemy)
    {
        if (enemy.InfluenceTried)
            return LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} a déjà refusé de céder.", $"{enemy.Name[l]} already refused to give up."));
        var monster = enemy.Monster!;
        if (monster.Abilities.Intelligence <= 3 || monster.IsOfType("Undead") || monster.IsOfType("Construct"))
            return LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} ne se laisse pas influencer.", $"{enemy.Name[l]} can’t be swayed."));
        bool alone = Enemies.Count > 1 && Enemies.All(e => e == enemy || e.Dead);
        if (!enemy.Bloodied && !alone)
            return LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} n’est pas prêt à céder (ni En péril ni seul).", $"{enemy.Name[l]} isn’t ready to give up (neither Bloodied nor alone)."));
        return null;
    }

    /// <summary>Null when the current party character can take the Influence action on <paramref name="targetId"/>.</summary>
    public LocalizedText? CanInfluence(string targetId) => Try(() => CheckInfluence(Find(targetId)));

    private void CheckInfluence(Combatant target)
    {
        EnsureCanAct();
        if (!Current.IsPlayer || target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (Current.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (UnwillingToYield(target) is { } reason)
            throw new LocalizedException(reason);
    }

    /// <summary>The skill an Influence check uses by default: the character's best among those that fit the creature.</summary>
    public Skill InfluenceSkill(Combatant c, Combatant target)
    {
        var stats = StatsOf(c);
        var skills = target.Monster is { } m && (m.IsOfType("Beast") || m.IsOfType("Monstrosity"))
            ? new[] { Skill.AnimalHandling, Skill.Intimidation }
            : new[] { Skill.Intimidation, Skill.Persuasion, Skill.Deception };
        return skills.MaxBy(stats.SkillModifier);
    }

    /// <summary>DC of an Influence check against a hesitant enemy: 15 or its Intelligence score, whichever is higher.</summary>
    public static int InfluenceDc(Combatant target) => Math.Max(15, target.Monster!.Abilities.Intelligence);

    /// <summary>
    /// Influence action urging an enemy to give up the fight: Charisma (Intimidation, Persuasion, Deception, Performance) or
    /// Wisdom (Animal Handling) check against <see cref="InfluenceDc"/>. On a success it surrenders (a beast flees): out of the
    /// fight, alive; on a failure it won't be urged again in this fight.
    /// </summary>
    public void Influence(string targetId, Skill? skill = null)
    {
        var target = Find(targetId);
        CheckInfluence(target);
        var c = Current;
        var used = skill ?? InfluenceSkill(c, target);
        if (!InfluenceSkills.Contains(used))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"L’Influence se fait par {string.Join(", ", InfluenceSkills.Select(s => RulesText.Name(s)[l]))}.",
                $"Influence uses {string.Join(", ", InfluenceSkills.Select(s => RulesText.Name(s)[l]))}.")));
        UseAction();
        EndHiding(c, new("parle", "speaks"));
        int dc = InfluenceDc(target);
        var result = D20TestResolver.Resolve(CreatureOf(c).BuildTest(D20TestSpec.Check(used, dc)), _random);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Influence : {target.Name[l]} doit cesser le combat. ",
                $"{c.Name[l]} takes the Influence action: {target.Name[l]} must stop fighting. ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(used)[lang]}"))[l]));
        if (result.Success != true)
        {
            target.InfluenceTried = true;
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} refuse et continue le combat.", $"  {target.Name[l]} refuses and keeps fighting.")));
            return;
        }
        bool flees = target.Monster!.IsOfType("Beast") || target.Monster.IsOfType("Monstrosity");
        target.Surrendered = true;
        target.Dead = true;
        if (target.GrappledBy is not null)
            EndGrapple(target, LocalizedText.Empty);
        Say(LocalizedText.Create(l => flees
                ? l.Pick($"  {target.Name[l]} renonce au combat et s’enfuit.", $"  {target.Name[l]} gives up the fight and flees.")
                : l.Pick($"  {target.Name[l]} jette ses armes et se rend.", $"  {target.Name[l]} throws down its weapons and surrenders.")),
            LocalizedText.Create(l => flees
                ? l.Pick($"{c.Name[l]} fait renoncer {target.Name[l]}, qui s’enfuit ({RulesText.Name(used)[l]}).", $"{c.Name[l]} makes {target.Name[l]} give up; it flees ({RulesText.Name(used)[l]}).")
                : l.Pick($"{c.Name[l]} obtient la reddition de {target.Name[l]} ({RulesText.Name(used)[l]}).", $"{c.Name[l]} gets {target.Name[l]} to surrender ({RulesText.Name(used)[l]}).")));
        CheckOutcome();
    }

    /// <summary>How an enemy out of the fight ended: dead, knocked out, surrendered (fled for a beast).</summary>
    public static LocalizedText OutOfFightName(Combatant enemy) =>
        enemy.KnockedOut ? new("assommé (Inconscient, vivant)", "knocked out (Unconscious, alive)")
        : enemy.Fled ? new("enfui (vivant)", "fled (alive)")
        : enemy.Surrendered ? enemy.Monster is { } m && (m.IsOfType("Beast") || m.IsOfType("Monstrosity"))
            ? new("enfui (vivant)", "fled (alive)") : new("s’est rendu (vivant)", "surrendered (alive)")
        : new("mort", "dead");

    // ───────────── Knocking Out a Creature ─────────────

    /// <summary>The player keeps the hero's Heroic Inspiration for later, or lets the engine spend it on the next failed saving throw (free).</summary>
    public void KeepInspiration(bool keep)
    {
        EnsureNotOver();
        Player.Sheet = Player.Sheet with { KeepInspiration = keep };
        Say(Inspiration.PreferenceNote(Player.Sheet));
    }

    /// <summary>Whether the player lets <paramref name="c"/> take this Reaction now (<see cref="ReactionSettings"/>); whoever is not a character of the party decides alone.</summary>
    /// <param name="measure">What a threshold compares: the damage, the spell's level.</param>
    /// <remarks>Asked last, once the Reaction can be taken and would be: the player may be asked (<see cref="Asker"/>).</remarks>
    private bool Reacts(Combatant c, string reaction, int measure = 0)
    {
        if (!c.IsPlayer)
            return true;
        if (Asker is not { } ask || ReactionSettings.Setting(c.Sheet, reaction) != ReactionSettings.Ask)
            return ReactionSettings.Allows(c.Sheet, reaction, measure, c.HitPoints, c.MaxHitPoints);
        var kind = ReactionSettings.All.First(k => k.Id == reaction);
        return ask(new(c, kind, kind.Name(StatsOf(c)) ?? new(reaction, reaction), measure));
    }

    /// <summary>The player sets how a member of the party takes a Reaction (free, whoever's turn it is).</summary>
    public void SetReaction(Combatant member, ReactionKind kind, int? setting)
    {
        EnsureNotOver();
        var (sheet, note) = ReactionSettings.Set(member.Sheet, StatsOf(member), kind, setting);
        member.Sheet = sheet;
        Say(note);
    }

    /// <summary>
    /// Knocking Out a Creature: the current party character's melee attacks that would reduce an enemy to 0 Hit Points leave
    /// it at 1 Hit Point and Unconscious instead (out of the fight, alive), or kill again (<paramref name="on"/> false). Free.
    /// </summary>
    public void KnockOut(bool on)
    {
        EnsureNotOver();
        var c = Current;
        if (!c.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        c.NonLethal = on;
        Say(LocalizedText.Create(l => on
            ? l.Pick($"{c.Name[l]} frappe pour assommer : un adversaire réduit à 0 PV au corps à corps tombe Inconscient à 1 PV au lieu de mourir.",
                $"{c.Name[l]} strikes to knock out: an enemy reduced to 0 HP by a melee attack falls Unconscious at 1 HP instead of dying.")
            : l.Pick($"{c.Name[l]} frappe de nouveau pour tuer.", $"{c.Name[l]} strikes to kill again.")));
    }

    /// <summary>Whether a blow reducing <paramref name="target"/> to 0 Hit Points knocks it out instead of killing it.</summary>
    private bool KnocksOut(Combatant attacker, AttackOption option, Combatant target) =>
        attacker.IsPlayer && attacker.NonLethal && option.Melee && !target.IsPlayer
        && !ImmuneTo(target, Condition.Unconscious);

    private static void KnockOutAtZero(Combatant target)
    {
        target.HitPoints = 1;
        target.KnockedOut = true;
        target.Dead = true;
        target.Conditions = target.Conditions.With(Condition.Unconscious).With(Condition.Prone);
    }

    // ───────────── Heroic Inspiration ─────────────

    /// <summary>
    /// A party character's failed saving throw is rerolled once with their Heroic Inspiration (expended; the new roll is kept).
    /// </summary>
    private D20TestResult Inspire(Combatant c, D20TestSetup setup, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false || result.AutoFailed)
            return result;
        if (c.Sheet.HeroicInspiration && !c.Sheet.KeepInspiration)
        {
            c.Sheet = c.Sheet with { HeroicInspiration = false };
            var first = Dice(result);
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} dépense son Inspiration héroïque et relance son jet raté {first}.",
                $"  {c.Name[l]} expends their Heroic Inspiration and rerolls their failed roll {first}.")));
            result = D20TestResolver.Resolve(setup, _random);
        }
        // A Bardic Inspiration die that can turn the failure.
        var sheet = c.Sheet;
        if (Characters.BardicDice.Boost(ref sheet, ref result, _random) is { } bardic)
        {
            c.Sheet = sheet;
            Say(LocalizedText.Create(l => $"  {c.Name[l]}{bardic[l]}"));
        }
        return result;
    }
}
