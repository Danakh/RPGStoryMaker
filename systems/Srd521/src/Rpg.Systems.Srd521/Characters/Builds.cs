using Rpg.Game.AutoPlay;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// A character raised to a level without a player, for simulations and tests (fights of an adventure written for level 3
/// played by each class): the choices of each new level follow <see cref="Recommended"/> (a sensible build per class: its
/// SRD subclass, the main ability raised at level 4, combat spells), any other choice is the first option the rules accept
/// (<see cref="AutoChoices"/>, like the automatic player).
/// </summary>
public static class Builds
{
    /// <summary>Choices by class id: choice id → selection. Applied when that choice is pending and offers these options.</summary>
    private static readonly IReadOnlyDictionary<string, (string Choice, string[] Selection)[]> Recommended = new Dictionary<string, (string, string[])[]>
    {
        ["fighter"] =
        [
            ("class.fighter.subclass", ["champion"]), ("class.fighter.weaponMastery4", ["longbow"]),
            ("class.fighter.feat4", ["ability-score-improvement"]), ("class.fighter.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]),
            ("class.fighter.feat6", ["ability-score-improvement"]), ("class.fighter.feat6/feat.abilityScoreImprovement.increases", ["Constitution", "Constitution"]),
            ("class.fighter.feat8", ["ability-score-improvement"]), ("class.fighter.feat8/feat.abilityScoreImprovement.increases", ["Constitution", "Dexterity"]),
            ("class.fighter.fightingStyle2", ["fighting-style-great-weapon-fighting"]),
            ("class.fighter.feat12", ["ability-score-improvement"]), ("class.fighter.feat12/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]),
            ("class.fighter.feat14", ["ability-score-improvement"]), ("class.fighter.feat14/feat.abilityScoreImprovement.increases", ["Constitution", "Constitution"]),
            ("class.fighter.feat16", ["ability-score-improvement"]), ("class.fighter.feat16/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]),
            ("class.fighter.weaponMastery16", ["handaxe"]),
            ("class.fighter.feat19", ["boon-of-combat-prowess"]), ("class.fighter.feat19/feat.boonOfCombatProwess.increase", ["Strength"]),
        ],
        ["rogue"] =
        [
            ("class.rogue.subclass", ["thief"]),
            ("class.rogue.feat4", ["ability-score-improvement"]), ("class.rogue.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"]),
            ("class.rogue.feat8", ["ability-score-improvement"]), ("class.rogue.feat8/feat.abilityScoreImprovement.increases", ["Constitution", "Constitution"]),
            ("class.rogue.feat10", ["ability-score-improvement"]), ("class.rogue.feat10/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.rogue.feat12", ["ability-score-improvement"]), ("class.rogue.feat12/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"]),
            ("class.rogue.feat16", ["ability-score-improvement"]), ("class.rogue.feat16/feat.abilityScoreImprovement.increases", ["Dexterity", "Intelligence"]),
            ("class.rogue.feat19", ["boon-of-the-night-spirit"]), ("class.rogue.feat19/feat.boonOfTheNightSpirit.increase", ["Dexterity"]),
        ],
        ["cleric"] =
        [
            ("class.cleric.prepared2", ["command"]), ("class.cleric.prepared3", ["spiritual-weapon"]), ("class.cleric.subclass", ["life-domain"]),
            ("class.cleric.feat4", ["ability-score-improvement"]), ("class.cleric.feat4/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.cleric.cantrips4", ["resistance"]), ("class.cleric.prepared4", ["sanctuary"]), ("class.cleric.prepared5", ["spirit-guardians", "dispel-magic"]),
            ("class.cleric.prepared6", ["daylight"]), ("class.cleric.blessedStrikes", ["divine-strike"]), ("class.cleric.prepared7", ["banishment"]),
            ("class.cleric.feat8", ["ability-score-improvement"]), ("class.cleric.feat8/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]),
            ("class.cleric.prepared8", ["guardian-of-faith"]), ("class.cleric.prepared9", ["flame-strike", "contagion"]), ("class.cleric.prepared10", ["insect-plague"]),
            ("class.cleric.prepared11", ["blade-barrier"]),
            ("class.cleric.feat12", ["ability-score-improvement"]), ("class.cleric.feat12/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.cleric.prepared13", ["fire-storm"]), ("class.cleric.prepared15", ["sunburst"]),
            ("class.cleric.feat16", ["ability-score-improvement"]), ("class.cleric.feat16/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]),
            ("class.cleric.prepared17", ["mass-heal"]), ("class.cleric.prepared18", ["power-word-heal"]),
            ("class.cleric.feat19", ["boon-of-fate"]), ("class.cleric.feat19/feat.boonOfFate.increase", ["Wisdom"]),
            ("class.cleric.prepared19", ["harm"]), ("class.cleric.prepared20", ["sunbeam"]),
        ],
        ["wizard"] =
        [
            ("class.wizard.spellbook2", ["shield", "charm-person"]), ("class.wizard.prepared2", ["thunderwave"]), ("class.wizard.scholar", ["Investigation"]),
            ("class.wizard.spellbook3", ["web", "hold-person"]), ("class.wizard.prepared3", ["web"]), ("class.wizard.subclass", ["evoker"]),
            ("class.wizard.evocationSavant", ["shatter", "scorching-ray"]),
            ("class.wizard.feat4", ["ability-score-improvement"]), ("class.wizard.feat4/feat.abilityScoreImprovement.increases", ["Intelligence", "Constitution"]),
            ("class.wizard.cantrips4", ["minor-illusion"]), ("class.wizard.spellbook4", ["invisibility", "misty-step"]), ("class.wizard.prepared4", ["shatter"]),
            ("class.wizard.evocationSavant5", ["lightning-bolt"]), ("class.wizard.spellbook5", ["fireball", "haste"]), ("class.wizard.prepared5", ["fireball", "haste"]),
            ("class.wizard.spellbook6", ["counterspell", "dispel-magic"]), ("class.wizard.prepared6", ["counterspell"]),
            ("class.wizard.evocationSavant7", ["ice-storm"]), ("class.wizard.spellbook7", ["greater-invisibility", "polymorph"]), ("class.wizard.prepared7", ["ice-storm"]),
            ("class.wizard.spellbook8", ["wall-of-fire", "banishment"]), ("class.wizard.prepared8", ["wall-of-fire"]),
            ("class.wizard.feat8", ["ability-score-improvement"]), ("class.wizard.feat8/feat.abilityScoreImprovement.increases", ["Intelligence", "Intelligence"]),
            ("class.wizard.evocationSavant9", ["cone-of-cold"]), ("class.wizard.spellbook9", ["wall-of-force", "hold-monster"]), ("class.wizard.prepared9", ["cone-of-cold", "wall-of-force"]),
            ("class.wizard.cantrips10", ["fire-bolt"]), ("class.wizard.spellbook10", ["telekinesis", "cloudkill"]), ("class.wizard.prepared10", ["cloudkill"]),
            ("class.wizard.evocationSavant11", ["chain-lightning"]), ("class.wizard.spellbook11", ["disintegrate", "sunbeam"]), ("class.wizard.prepared11", ["chain-lightning"]),
            ("class.wizard.feat12", ["ability-score-improvement"]), ("class.wizard.feat12/feat.abilityScoreImprovement.increases", ["Intelligence", "Intelligence"]),
            ("class.wizard.spellbook12", ["freezing-sphere", "wall-of-ice"]),
            ("class.wizard.evocationSavant13", ["delayed-blast-fireball"]), ("class.wizard.spellbook13", ["forcecage", "prismatic-spray"]), ("class.wizard.prepared13", ["delayed-blast-fireball"]),
            ("class.wizard.spellbook14", ["arcane-sword", "etherealness"]), ("class.wizard.prepared14", ["arcane-sword"]),
            ("class.wizard.evocationSavant15", ["sunburst"]), ("class.wizard.spellbook15", ["antimagic-field", "clone"]), ("class.wizard.prepared15", ["sunburst"]),
            ("class.wizard.spellbook16", ["mind-blank", "vampiric-touch"]), ("class.wizard.prepared16", ["polymorph", "banishment"]),
            ("class.wizard.feat16", ["ability-score-improvement"]), ("class.wizard.feat16/feat.abilityScoreImprovement.increases", ["Intelligence", "Intelligence"]),
            ("class.wizard.evocationSavant17", ["meteor-swarm"]), ("class.wizard.spellbook17", ["time-stop", "wish"]), ("class.wizard.prepared17", ["meteor-swarm"]),
            ("class.wizard.spellbook18", ["imprisonment", "prismatic-wall"]), ("class.wizard.prepared18", ["time-stop"]),
            ("class.wizard.spellMastery1", ["charm-person"]), ("class.wizard.spellMastery2", ["hold-person"]),
            ("class.wizard.spellbook19", ["power-word-kill", "gate"]), ("class.wizard.prepared19", ["wish"]),
            ("class.wizard.feat19", ["boon-of-spell-recall"]), ("class.wizard.feat19/feat.boonOfSpellRecall.increase", ["Intelligence"]),
            ("class.wizard.spellbook20", ["astral-projection", "foresight"]), ("class.wizard.prepared20", ["foresight"]),
            ("class.wizard.signatureSpells", ["dispel-magic", "vampiric-touch"]),
        ],
        ["barbarian"] =
        [
            ("class.barbarian.subclass", ["path-of-the-berserker"]), ("class.barbarian.primalKnowledge", ["AnimalHandling"]),
            ("class.barbarian.feat4", ["ability-score-improvement"]), ("class.barbarian.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]),
            ("class.barbarian.weaponMastery4", ["longsword"]),
            ("class.barbarian.feat8", ["ability-score-improvement"]), ("class.barbarian.feat8/feat.abilityScoreImprovement.increases", ["Strength", "Constitution"]),
            ("class.barbarian.feat12", ["ability-score-improvement"]), ("class.barbarian.feat12/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]),
            ("class.barbarian.feat16", ["ability-score-improvement"]), ("class.barbarian.feat16/feat.abilityScoreImprovement.increases", ["Strength", "Constitution"]),
            ("class.barbarian.feat19", ["boon-of-irresistible-offense"]), ("class.barbarian.feat19/feat.boonOfIrresistibleOffense.increase", ["Strength"]),
        ],
        ["bard"] =
        [
            ("class.bard.expertise", ["Performance", "Persuasion"]), ("class.bard.prepared2", ["cure-wounds"]),
            ("class.bard.subclass", ["college-of-lore"]), ("class.bard.loreSkills", ["Arcana", "History", "Medicine"]), ("class.bard.prepared3", ["shatter"]),
            ("class.bard.cantrips4", ["mage-hand"]), ("class.bard.prepared4", ["invisibility"]),
            ("class.bard.feat4", ["ability-score-improvement"]), ("class.bard.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.bard.prepared5", ["hypnotic-pattern", "fear"]),
            ("class.bard.prepared6", ["dispel-magic"]), ("class.bard.discoveries1", ["fireball"]), ("class.bard.discoveries2", ["spirit-guardians"]),
            ("class.bard.prepared7", ["confusion"]), ("class.bard.feat8", ["ability-score-improvement"]), ("class.bard.feat8/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.bard.prepared8", ["dimension-door"]), ("class.bard.expertise9", ["Arcana", "Insight"]), ("class.bard.prepared9", ["hold-monster", "mass-cure-wounds"]),
            ("class.bard.cantrips10", ["prestidigitation"]), ("class.bard.prepared10", ["cone-of-cold"]),
            ("class.bard.prepared11", ["heal"]),
            ("class.bard.feat12", ["ability-score-improvement"]), ("class.bard.feat12/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.bard.prepared13", ["fire-storm"]), ("class.bard.prepared15", ["sunburst"]),
            ("class.bard.feat16", ["ability-score-improvement"]), ("class.bard.feat16/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.bard.prepared17", ["foresight"]), ("class.bard.prepared18", ["mass-heal"]),
            ("class.bard.feat19", ["boon-of-spell-recall"]), ("class.bard.feat19/feat.boonOfSpellRecall.increase", ["Charisma"]),
            ("class.bard.prepared19", ["weird"]), ("class.bard.prepared20", ["wish"]),
        ],
        ["druid"] =
        [
            ("class.druid.wildShapeForms", ["wolf", "boar", "riding-horse", "rat"]), ("class.druid.prepared2", ["healing-word"]),
            ("class.druid.subclass", ["circle-of-the-land"]), ("class.druid.land", ["temperate"]), ("class.druid.prepared3", ["barkskin"]),
            ("class.druid.cantrips4", ["druidcraft"]), ("class.druid.prepared4", ["pass-without-trace"]), ("class.druid.wildShapeForms4", ["giant-rat", "spider"]),
            ("class.druid.feat4", ["ability-score-improvement"]), ("class.druid.feat4/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]),
            ("class.druid.prepared5", ["revivify", "dispel-magic"]),
            ("class.druid.prepared6", ["call-lightning"]), ("class.druid.elementalFury", ["primal-strike"]), ("class.druid.prepared7", ["wall-of-fire"]),
            ("class.druid.wildShapeForms8", ["brown-bear", "eagle"]), ("class.druid.feat8", ["ability-score-improvement"]),
            ("class.druid.feat8/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]), ("class.druid.prepared8", ["conjure-woodland-beings"]),
            ("class.druid.prepared9", ["conjure-elemental", "greater-restoration"]), ("class.druid.prepared10", ["mass-cure-wounds"]),
            ("class.druid.prepared11", ["wall-of-thorns"]),
            ("class.druid.feat12", ["ability-score-improvement"]), ("class.druid.feat12/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]),
            ("class.druid.prepared13", ["fire-storm"]), ("class.druid.prepared15", ["sunburst"]),
            ("class.druid.feat16", ["ability-score-improvement"]), ("class.druid.feat16/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.druid.prepared17", ["storm-of-vengeance"]), ("class.druid.prepared18", ["foresight"]),
            ("class.druid.feat19", ["boon-of-dimensional-travel"]), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", ["Wisdom"]),
            ("class.druid.prepared19", ["heal"]), ("class.druid.prepared20", ["sunbeam"]),
        ],
        ["monk"] =
        [
            ("class.monk.subclass", ["warrior-of-the-open-hand"]),
            ("class.monk.feat4", ["ability-score-improvement"]), ("class.monk.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Wisdom"]),
            ("class.monk.feat8", ["ability-score-improvement"]), ("class.monk.feat8/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.monk.feat12", ["ability-score-improvement"]), ("class.monk.feat12/feat.abilityScoreImprovement.increases", ["Dexterity", "Wisdom"]),
            ("class.monk.feat16", ["ability-score-improvement"]), ("class.monk.feat16/feat.abilityScoreImprovement.increases", ["Dexterity", "Wisdom"]),
            ("class.monk.feat19", ["boon-of-irresistible-offense"]), ("class.monk.feat19/feat.boonOfIrresistibleOffense.increase", ["Dexterity"]),
        ],
        ["paladin"] =
        [
            ("class.paladin.fightingStyle", ["feat"]), ("class.paladin.fightingStyleFeat", ["fighting-style-defense"]), ("class.paladin.prepared2", ["divine-favor"]),
            ("class.paladin.prepared3", ["bless"]), ("class.paladin.subclass", ["oath-of-devotion"]),
            ("class.paladin.prepared4", ["cure-wounds"]), ("class.paladin.feat4", ["ability-score-improvement"]),
            ("class.paladin.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]), ("class.paladin.prepared5", ["shining-smite"]),
            ("class.paladin.prepared7", ["command"]), ("class.paladin.feat8", ["ability-score-improvement"]), ("class.paladin.feat8/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.paladin.prepared9", ["revivify", "magic-weapon"]),
            ("class.paladin.prepared11", ["daylight"]),
            ("class.paladin.feat12", ["ability-score-improvement"]), ("class.paladin.feat12/feat.abilityScoreImprovement.increases", ["Charisma", "Wisdom"]),
            ("class.paladin.prepared13", ["banishment"]), ("class.paladin.prepared15", ["death-ward"]),
            ("class.paladin.feat16", ["ability-score-improvement"]), ("class.paladin.feat16/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.paladin.prepared17", ["aura-of-life", "dispel-evil-and-good"]),
            ("class.paladin.feat19", ["boon-of-truesight"]), ("class.paladin.feat19/feat.boonOfTruesight.increase", ["Charisma"]),
            ("class.paladin.prepared19", ["greater-restoration"]),
        ],
        ["ranger"] =
        [
            ("class.ranger.expertise", ["Stealth"]), ("class.ranger.languages", ["dwarvish", "giant"]), ("class.ranger.fightingStyle", ["feat"]),
            ("class.ranger.fightingStyleFeat", ["fighting-style-archery"]), ("class.ranger.prepared2", ["longstrider"]),
            ("class.ranger.prepared3", ["alarm"]), ("class.ranger.subclass", ["hunter"]), ("class.ranger.huntersPrey", ["colossus-slayer"]),
            ("class.ranger.prepared4", ["jump"]), ("class.ranger.feat4", ["ability-score-improvement"]),
            ("class.ranger.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"]), ("class.ranger.prepared5", ["barkskin"]),
            ("class.ranger.defensiveTactics", ["multiattack-defense"]), ("class.ranger.prepared7", ["pass-without-trace"]), ("class.ranger.feat8", ["ability-score-improvement"]),
            ("class.ranger.feat8/feat.abilityScoreImprovement.increases", ["Dexterity", "Constitution"]), ("class.ranger.expertise9", ["Survival", "Perception"]),
            ("class.ranger.prepared9", ["conjure-animals", "plant-growth"]),
            ("class.ranger.prepared11", ["protection-from-energy"]),
            ("class.ranger.feat12", ["ability-score-improvement"]), ("class.ranger.feat12/feat.abilityScoreImprovement.increases", ["Dexterity", "Wisdom"]),
            ("class.ranger.prepared13", ["freedom-of-movement"]), ("class.ranger.prepared15", ["stoneskin"]),
            ("class.ranger.feat16", ["ability-score-improvement"]), ("class.ranger.feat16/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"]),
            ("class.ranger.prepared17", ["locate-creature", "greater-restoration"]),
            ("class.ranger.feat19", ["boon-of-dimensional-travel"]), ("class.ranger.feat19/feat.boonOfDimensionalTravel.increase", ["Dexterity"]),
            ("class.ranger.prepared19", ["tree-stride"]),
        ],
        ["sorcerer"] =
        [
            ("class.sorcerer.metamagic", ["quickened", "heightened"]), ("class.sorcerer.prepared2", ["sleep", "burning-hands"]),
            ("class.sorcerer.subclass", ["draconic-sorcery"]), ("class.sorcerer.prepared3", ["scorching-ray", "hold-person"]),
            ("class.sorcerer.cantrips4", ["ray-of-frost"]), ("class.sorcerer.prepared4", ["misty-step"]),
            ("class.sorcerer.feat4", ["ability-score-improvement"]), ("class.sorcerer.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.sorcerer.prepared5", ["fireball", "haste"]),
            ("class.sorcerer.elementalAffinity", ["fire"]), ("class.sorcerer.prepared6", ["counterspell"]), ("class.sorcerer.prepared7", ["ice-storm"]),
            ("class.sorcerer.feat8", ["ability-score-improvement"]), ("class.sorcerer.feat8/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.sorcerer.prepared8", ["wall-of-fire"]), ("class.sorcerer.prepared9", ["cone-of-cold", "hold-monster"]),
            ("class.sorcerer.cantrips10", ["fire-bolt"]), ("class.sorcerer.metamagic10", ["empowered", "twinned"]), ("class.sorcerer.prepared10", ["cloudkill"]),
            ("class.sorcerer.prepared11", ["chain-lightning"]),
            ("class.sorcerer.feat12", ["ability-score-improvement"]), ("class.sorcerer.feat12/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.sorcerer.prepared13", ["delayed-blast-fireball"]),
            ("class.sorcerer.prepared15", ["sunburst"]),
            ("class.sorcerer.feat16", ["ability-score-improvement"]), ("class.sorcerer.feat16/feat.abilityScoreImprovement.increases", ["Constitution", "Constitution"]),
            ("class.sorcerer.prepared17", ["meteor-swarm"]), ("class.sorcerer.metamagic17", ["distant", "subtle"]),
            ("class.sorcerer.prepared18", ["time-stop"]),
            ("class.sorcerer.prepared19", ["wish"]),
            ("class.sorcerer.feat19", ["boon-of-dimensional-travel"]), ("class.sorcerer.feat19/feat.boonOfDimensionalTravel.increase", ["Charisma"]),
            ("class.sorcerer.prepared20", ["power-word-kill"]),
        ],
        ["warlock"] =
        [
            ("class.warlock.invocation2", ["agonizing-blast"]), ("class.warlock.invocation2b", ["armor-of-shadows"]), ("class.warlock.prepared2", ["charm-person"]),
            ("class.warlock.subclass", ["fiend-patron"]), ("class.warlock.prepared3", ["hold-person"]),
            ("class.warlock.cantrips4", ["chill-touch"]), ("class.warlock.prepared4", ["misty-step"]),
            ("class.warlock.feat4", ["ability-score-improvement"]), ("class.warlock.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]),
            ("class.warlock.invocation5", ["repelling-blast"]), ("class.warlock.invocation5b", ["eldritch-mind"]), ("class.warlock.prepared5", ["counterspell"]),
            ("class.warlock.prepared6", ["hypnotic-pattern"]), ("class.warlock.invocation7", ["mask-of-many-faces"]), ("class.warlock.prepared7", ["banishment"]),
            ("class.warlock.feat8", ["ability-score-improvement"]), ("class.warlock.feat8/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.warlock.prepared8", ["blight"]), ("class.warlock.invocation9", ["visions-of-distant-realms"]), ("class.warlock.prepared9", ["hold-monster"]),
            ("class.warlock.cantrips10", ["poison-spray"]), ("class.warlock.fiendishResilience", ["fire"]),
            ("class.warlock.prepared11", ["dream"]), ("class.warlock.arcanum11", ["circle-of-death"]),
            ("class.warlock.feat12", ["ability-score-improvement"]), ("class.warlock.feat12/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.warlock.invocation12", ["devils-sight"]),
            ("class.warlock.prepared13", ["mislead"]), ("class.warlock.arcanum13", ["finger-of-death"]),
            ("class.warlock.prepared15", ["vampiric-touch"]), ("class.warlock.arcanum15", ["power-word-stun"]),
            ("class.warlock.invocation15", ["one-with-shadows"]),
            ("class.warlock.feat16", ["ability-score-improvement"]), ("class.warlock.feat16/feat.abilityScoreImprovement.increases", ["Charisma", "Constitution"]),
            ("class.warlock.prepared17", ["scrying"]), ("class.warlock.arcanum17", ["power-word-kill"]),
            ("class.warlock.invocation18", ["whispers-of-the-grave"]),
            ("class.warlock.feat19", ["boon-of-fate"]), ("class.warlock.feat19/feat.boonOfFate.increase", ["Charisma"]),
            ("class.warlock.prepared19", ["planar-binding"]),
        ],
    };

    /// <summary>
    /// What to propose to a player for a pending choice: the choice of the class's pregenerated character, else of its
    /// recommended build; null when neither has one that is offered here.
    /// </summary>
    internal static IReadOnlyList<string>? Advised(CharacterSheet sheet, PendingChoice choice)
    {
        // A multiclassed character: the choice says which class it is for ("class.fighter.skills").
        var classId = choice.ChoiceId.Split('.') is ["class", var id, ..] ? id : sheet.ClassId;
        var advised = Pregenerated.OfClass(classId)?.Choices.GetValueOrDefault(choice.ChoiceId)
            ?? (Recommended.GetValueOrDefault(classId) ?? []).FirstOrDefault(r => r.Choice == choice.ChoiceId).Selection;
        if (choice.Kind == PendingChoiceKind.Skills && advised is not null && Pregenerated.OfClass(classId)?.BaseAbilityScores is { } scores)
            // The background may already give an advised skill: another one the class is good at takes its place.
            advised = [.. choice.Options.Select(o => o.Id).OrderByDescending(advised.Contains)
                .ThenByDescending(id => scores[Skills.AbilityOf(Enum.Parse<Skill>(id))]).Take(choice.Count)];
        return advised is not null && advised.Count == choice.Count && advised.All(a => choice.Options.Any(o => o.Id == a)) ? advised : null;
    }

    /// <summary>
    /// <paramref name="sheet"/> at <paramref name="level"/> (never lowered), with the Experience Points of that level, every
    /// choice made and full Hit Points. Throws <see cref="InvalidOperationException"/> when the choices cannot be completed.
    /// </summary>
    public static CharacterSheet AtLevel(CharacterSheet sheet, int level, RulesCatalog catalog)
    {
        level = Math.Clamp(level, 1, Advancement.LevelCap(sheet, catalog));
        if (level > sheet.Level)
            sheet = Advancement.Apply(sheet with { Experience = Math.Max(sheet.Experience, Advancement.ExperienceThresholds[level - 1]) }, catalog).Sheet;
        // A character built at a level has not just gained it: nothing is offered to replace.
        sheet = Complete(sheet, catalog) with { LevelUpReplacementReady = false };
        return CharacterCreation.WithFullHitPoints(sheet, catalog);
    }

    /// <summary>The sheet with its pending choices made: the recommended ones, then the first accepted option.</summary>
    public static CharacterSheet Complete(CharacterSheet sheet, RulesCatalog catalog)
    {
        var recommended = Recommended.GetValueOrDefault(sheet.ClassId) ?? [];
        var tried = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
            var next = evaluation.PendingChoices
                .Select(pending => (Pending: pending, Pick: recommended.FirstOrDefault(r => r.Choice == pending.ChoiceId)))
                .FirstOrDefault(p => p.Pick.Selection is not null && tried.Add(p.Pending.ChoiceId));
            if (next.Pending is null)
                break;
            // A recommendation the rules do not offer here (another build of the class) is left to the automatic choice.
            if (next.Pending.Options.Count > 0 && !next.Pick.Selection.All(s => next.Pending.Options.Any(o => o.Id == s)))
                continue;
            var chosen = sheet.WithChoice(next.Pending.ChoiceId, next.Pick.Selection);
            if (CharacterEvaluator.Evaluate(chosen, catalog).Errors.Count <= evaluation.Errors.Count)
                sheet = chosen;
        }

        if (CharacterEvaluator.Evaluate(sheet, catalog).PendingChoices.Count == 0)
            return sheet;
        return new Srd521CharacterCreator(new Srd521GameRules(catalog), null).ResolveChoices(sheet)
            ?? throw new InvalidOperationException($"No automatic choices found for {sheet.Name} ({sheet.ClassId}) at level {sheet.Level}.");
    }
}
