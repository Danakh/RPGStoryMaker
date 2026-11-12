using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The SRD actions of the party besides attacking that the other partial files leave out — Ready (« Intention »), Study
/// (« Étude »), Search (« Observation ») — and the monsters hiding with Nimble Escape (« Fuite agile »).
/// Zones: a readied attack answers an enemy that steps into melee or attacks; spells can't be readied yet.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Ready ─────────────

    /// <summary>Null when the current party character can take the Ready action (an attack held for its Reaction).</summary>
    public LocalizedText? CanReady(string? optionId = null, string? targetId = null) => Try(() => CheckReady(optionId, targetId));

    private void CheckReady(string? optionId, string? targetId)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (c.Readied)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} a déjà une Intention.", $"{c.Name[l]} is already holding a readied action.")));
        if (optionId is not null)
            Option(c, optionId);
        if (targetId is not null && Find(targetId) is { } target && (target.Dead || target.IsPlayer))
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (AttacksOf(c).Count == 0)
            throw new LocalizedException("Aucune attaque à tenir prête.", "No attack to ready.");
    }

    /// <summary>
    /// Ready action (« Intention »): the character holds one attack (<paramref name="optionId"/>, else the best one then) for
    /// their Reaction, until the start of their next turn; it is made as soon as an enemy (<paramref name="targetId"/>, else
    /// any) steps into melee with the party or attacks, if the attack reaches it.
    /// </summary>
    public void Ready(string? optionId = null, string? targetId = null)
    {
        CheckReady(optionId, targetId);
        UseAction();
        var c = Current;
        c.Readied = true;
        c.ReadiedOption = optionId;
        c.ReadiedTarget = targetId;
        var weapon = optionId is null ? null : Option(c, optionId).Name;
        var target = targetId is null ? null : Find(targetId).Name;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Intention : ", $"{c.Name[l]} takes the Ready action: ")
            + (weapon is null ? l.Pick("une attaque", "an attack") : weapon[l])
            + l.Pick(" tenue prête contre ", " held ready against ")
            + (target is null ? l.Pick("le premier adversaire qui s’approche ou attaque", "the first enemy who comes close or attacks") : target[l] + l.Pick(" s’il s’approche ou attaque", " if it comes close or attacks"))
            + l.Pick(" (Réaction, jusqu’à son prochain tour).", " (Reaction, until their next turn).")));
    }

    private void EndReady(Combatant c)
    {
        c.Readied = false;
        c.ReadiedOption = null;
        c.ReadiedTarget = null;
        Say(LocalizedText.Create(l => l.Pick($"  L’Intention de {c.Name[l]} prend fin sans avoir servi.", $"  {c.Name[l]}’s readied action ends unused.")));
    }

    /// <summary>An enemy stepped into melee or attacked: the party characters holding a readied attack against it make it.</summary>
    private void TriggerReadied(Combatant enemy)
    {
        foreach (var member in Party.Where(p => p.Readied && (p.ReadiedTarget is null || p.ReadiedTarget == enemy.Id)).ToList())
        {
            if (IsOver || enemy.Dead)
                return;
            if (member.IsDown || member.Incapacitated || member.ReactionUsed)
                continue;
            var option = As(member, () => AttacksOf(member)
                .Where(o => (member.ReadiedOption is null || o.Id == member.ReadiedOption) && CheckAttack(member, o, enemy) is null)
                .MaxBy(o => ExpectedDamage(member, o, enemy, RangeBetween(member, enemy))));
            if (option is null)
                continue;
            member.Readied = false;
            member.ReadiedOption = member.ReadiedTarget = null;
            member.ReactionUsed = true;
            ResolveAttack(member, option, enemy, AttackKind.Readied);
            CheckOutcome();
        }
    }

    // ───────────── Study ─────────────

    /// <summary>
    /// The skill a Study action about a creature uses (SRD "Areas of Knowledge"): Arcana for Aberrations, Constructs,
    /// Elementals, Fey and Monstrosities; History for Giants and Humanoids; Nature for Beasts, Dragons, Oozes and Plants;
    /// Religion for Celestials, Fiends and Undead.
    /// </summary>
    public static Skill StudySkill(MonsterDefinition monster) =>
        new[] { "Celestial", "Fiend", "Undead" }.Any(monster.IsOfType) ? Skill.Religion
        : new[] { "Beast", "Dragon", "Ooze", "Plant" }.Any(monster.IsOfType) ? Skill.Nature
        : new[] { "Giant", "Humanoid" }.Any(monster.IsOfType) ? Skill.History
        : Skill.Arcana;

    /// <summary>DC of a Study action about a creature (the SRD sets none): 10 + its Challenge Rating, rounded down.</summary>
    public static int StudyDc(MonsterDefinition monster) => 10 + (int)Math.Floor(ChallengeRatings.Value(monster.ChallengeRating));

    /// <summary>Null when the current party character can take the Study action about <paramref name="targetId"/>.</summary>
    public LocalizedText? CanStudy(string targetId) => Try(() => CheckStudy(Find(targetId)));

    private void CheckStudy(Combatant target)
    {
        EnsureCanAct();
        if (!Current.IsPlayer || target.IsPlayer || target.Monster is null || target.Dead)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (target.Studied)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Monster.Name[l]} : déjà étudié dans ce combat.", $"{target.Monster.Name[l]}: already studied in this fight.")));
        if (Current.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
    }

    /// <summary>
    /// Study action (« Étude »): an Intelligence check (<see cref="StudySkill"/>, DC <see cref="StudyDc"/>) recalling what is
    /// known of the creature — on a success the log gives its defenses, traits and weakest saving throw. Once per kind of
    /// creature and fight.
    /// </summary>
    public void Study(string targetId)
    {
        var target = Find(targetId);
        CheckStudy(target);
        UseAction();
        var c = Current;
        var monster = target.Monster!;
        foreach (var same in Enemies.Where(e => e.Monster?.Id == monster.Id))
            same.Studied = true;
        var skill = StudySkill(monster);
        int dc = StudyDc(monster);
        var result = D20TestResolver.Resolve(StatsOf(c).BuildTest(D20TestSpec.Check(skill, dc)), _random);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Étude : que sait-on de {monster.Name[l]} ? ", $"{c.Name[l]} takes the Study action: what is known of {monster.Name[l]}? ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(skill)[lang]}"))[l]));
        if (result.Success != true)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} ne se souvient de rien d’utile.", $"  {c.Name[l]} recalls nothing useful.")));
            return;
        }
        Say(Knowledge(monster));
    }

    /// <summary>What a successful Study recalls of a creature: type, AC, defenses, traits, its weakest saving throw.</summary>
    public static LocalizedText Knowledge(MonsterDefinition monster) => LocalizedText.Create(l =>
    {
        var parts = new List<string> { monster.Type[l], l.Pick($"CA {monster.ArmorClass}", $"AC {monster.ArmorClass}") };
        string Types(IEnumerable<DamageType> types) => string.Join(", ", types.Select(t => RulesText.Name(t)[l]));
        if (monster.Vulnerabilities.Count > 0)
            parts.Add(l.Pick("Vulnérabilités : ", "Vulnerabilities: ") + Types(monster.Vulnerabilities));
        if (monster.Resistances.Count > 0)
            parts.Add(l.Pick("Résistances : ", "Resistances: ") + Types(monster.Resistances));
        var immune = monster.Immunities.Select(t => RulesText.Name(t)[l]).Concat(monster.ConditionImmunities.Select(c => RulesText.Name(c)[l])).ToList();
        if (monster.ExhaustionImmunity)
            immune.Add(l.Pick("Épuisement", "Exhaustion"));
        if (immune.Count > 0)
            parts.Add(l.Pick("Immunités : ", "Immunities: ") + string.Join(", ", immune));
        if (monster.Traits.Count > 0)
            parts.Add(l.Pick("Aptitudes : ", "Traits: ") + string.Join(", ", monster.Traits.Select(t => t.Name[l])));
        var weakest = Enum.GetValues<Ability>().MinBy(monster.SavingThrow);
        parts.Add(l.Pick($"jet de sauvegarde le plus faible : {RulesText.Name(weakest)[l]} ({RulesText.Signed(monster.SavingThrow(weakest))})",
            $"weakest saving throw: {RulesText.Name(weakest)[l]} ({RulesText.Signed(monster.SavingThrow(weakest))})"));
        return "  " + monster.Name[l] + l.Pick(" : ", ": ") + string.Join(" ; ", parts) + ".";
    });

    // ───────────── Search (the party) ─────────────

    /// <summary>Null when the current party character can take the Search action to find hidden enemies.</summary>
    public LocalizedText? CanSearch() => Try(CheckSearch);

    private void CheckSearch()
    {
        EnsureCanAct();
        if (!Current.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (!Enemies.Any(e => !e.Dead && e.HideDc > 0))
            throw new LocalizedException("Aucun adversaire caché à chercher.", "No hidden enemy to look for.");
        if (Current.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
    }

    /// <summary>
    /// Search action (« Observation ») of a party character: a Wisdom (Perception) check; every hidden enemy whose Stealth
    /// total it reaches is found.
    /// </summary>
    public void Search()
    {
        CheckSearch();
        UseAction();
        var c = Current;
        var hidden = Enemies.Where(e => !e.Dead && e.HideDc > 0).ToList();
        var result = D20TestResolver.Resolve(StatsOf(c).BuildTest(D20TestSpec.Check(Skill.Perception, hidden.Min(e => e.HideDc))), _random);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Observation : ", $"{c.Name[l]} takes the Search action: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(Skill.Perception)[lang]}"))[l]));
        foreach (var enemy in hidden.Where(e => result.Total >= e.HideDc))
            EndHiding(enemy, LocalizedText.Create(l => l.Pick($"{c.Name[l]} le repère", $"{c.Name[l]} finds it")));
    }

    // ───────────── Monsters hiding (Nimble Escape) ─────────────

    /// <summary>
    /// Whether a monster can hide now with Nimble Escape (Bonus Action): out of the sight of every party character still
    /// standing — in Darkness they can't see through, or behind Three-Quarters (or Total) Cover with no party character in melee.
    /// </summary>
    public bool CanMonsterHide(Combatant monster)
    {
        if (monster.IsPlayer || monster.Dead || monster.Incapacitated || monster.BonusActionUsed || monster.HideDc > 0
            || monster.Monster?.Has<NimbleEscapeTrait>() != true)
            return false;
        var watchers = Party.Where(p => !p.IsDown && !p.Incapacitated).ToList();
        if (watchers.Count == 0)
            return false;
        bool behindCover = Cover is FightCover.ThreeQuarters or FightCover.Total && monster.Range != CombatRange.Melee;
        return behindCover || watchers.All(p => !CanSee(p, monster));
    }

    /// <summary>
    /// A monster's Hide action through Nimble Escape (Bonus Action): a DC 15 Dexterity (Stealth) check; on a success it has the
    /// Invisible condition while hidden (Advantage on its next attack, which reveals it), and its total is the DC of the
    /// party's Search.
    /// </summary>
    internal void MonsterHide(Combatant monster)
    {
        monster.BonusActionUsed = true;
        var trait = monster.Monster!.Traits.OfType<NimbleEscapeTrait>().First().Name;
        var setup = MonsterTest(monster, D20TestSpec.Check(Skill.Stealth, 15), RulesText.Abbreviation(Ability.Dexterity), monster.Monster.SkillModifier(Skill.Stealth));
        var result = D20TestResolver.Resolve(setup, _random);
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} entreprend l’action Furtivité ({trait[l]}) : ", $"{monster.Name[l]} takes the Hide action ({trait[l]}): ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{monster.Name[lang]}, {RulesText.Name(Skill.Stealth)[lang]}"))[l]));
        if (result.Success != true)
            return;
        monster.HideDc = result.Total;
        monster.Conditions = monster.Conditions.With(Condition.Invisible);
        Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} est caché (Invisible ; DD {monster.HideDc} pour le trouver).", $"  {monster.Name[l]} is hidden (Invisible; DC {monster.HideDc} to find it).")));
    }
}
