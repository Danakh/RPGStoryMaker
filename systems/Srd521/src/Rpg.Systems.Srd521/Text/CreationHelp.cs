using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Text;

/// <summary>
/// What the choices of a character creation are for, in a sentence or two for a player who does not know the rules (the
/// tooltips of the creation). Abilities and skills follow the SRD's tables; the words on the classes are the game's own.
/// </summary>
public static class CreationHelp
{
    private static LocalizedText L(string french, string english) => new(french, english);

    /// <summary>How a score becomes a bonus.</summary>
    public static readonly LocalizedText Modifier = L(
        "Une valeur de 10 est la moyenne ; tous les 2 points au-dessus donnent +1 aux jets (12 : +1, 14 : +2, 16 : +3), 8 donne −1.",
        "A score of 10 is average; every 2 points above it give +1 to rolls (12: +1, 14: +2, 16: +3), 8 gives −1.");

    public static LocalizedText Of(Ability ability) => ability switch
    {
        Ability.Strength => L(
            "La puissance physique : toucher et blesser avec la plupart des armes de corps à corps, porter du poids et une armure lourde, sauter, briser (Athlétisme).",
            "Physical might: hitting and hurting with most melee weapons, carrying weight and heavy armor, jumping, breaking things (Athletics)."),
        Ability.Dexterity => L(
            "L’agilité, les réflexes et l’équilibre : les armes à distance et de finesse, la classe d’armure, agir tôt en combat (Initiative), se cacher, crocheter, esquiver une explosion.",
            "Agility, reflexes, and balance: ranged and finesse weapons, Armor Class, acting early in a fight (Initiative), hiding, picking locks, dodging a blast."),
        Ability.Constitution => L(
            "La santé et l’endurance : les points de vie de chaque niveau, résister au poison et à la fatigue, garder sa Concentration sur un sort. Utile à toutes les classes.",
            "Health and stamina: the Hit Points of every level, resisting poison and fatigue, keeping Concentration on a spell. Useful to every class."),
        Ability.Intelligence => L(
            "Le raisonnement et la mémoire : les sorts du Magicien, connaître la magie, l’histoire, la nature et les religions, enquêter.",
            "Reasoning and memory: the Wizard’s spells, knowing about magic, history, nature and religions, investigating."),
        Ability.Wisdom => L(
            "Le discernement et la fermeté mentale : les sorts du Clerc, du Druide et du Rôdeur, remarquer ce qui est caché, deviner les intentions, résister aux charmes et à la peur.",
            "Perceptiveness and mental fortitude: the spells of Clerics, Druids and Rangers, noticing what is hidden, reading intentions, resisting charms and fear."),
        Ability.Charisma => L(
            "La confiance en soi, l’aplomb et le charme : les sorts du Barde, de l’Ensorceleur, de l’Occultiste et du Paladin, convaincre, mentir, intimider.",
            "Confidence, poise, and charm: the spells of Bards, Paladins, Sorcerers and Warlocks, persuading, lying, intimidating."),
        _ => throw new ArgumentOutOfRangeException(nameof(ability)),
    };

    /// <summary>The SRD's "Skills" table: the ability of the skill, then its example uses.</summary>
    public static LocalizedText Of(Skill skill)
    {
        var use = skill switch
        {
            Skill.Acrobatics => L("rester debout lorsque l’équilibre est précaire ou accomplir un exercice acrobatique.", "stay on your feet in a tricky situation, or perform an acrobatic stunt."),
            Skill.AnimalHandling => L("apaiser ou dresser un animal, ou lui faire adopter un certain comportement.", "calm or train an animal, or get an animal to behave in a certain way."),
            Skill.Arcana => L("se souvenir de détails concernant des sorts, des objets magiques ou les plans d’existence.", "recall lore about spells, magic items, and the planes of existence."),
            Skill.Athletics => L("sauter plus loin que la normale, garder la tête hors de l’eau dans des flots violents ou briser quelque chose.", "jump farther than normal, stay afloat in rough water, or break something."),
            Skill.Deception => L("mentir de manière convaincante ou se déguiser sans éveiller les soupçons.", "tell a convincing lie, or wear a disguise convincingly."),
            Skill.History => L("se souvenir de détails historiques (événements, peuples, nations et cultures).", "recall lore about historical events, people, nations, and cultures."),
            Skill.Insight => L("reconnaître l’humeur et les intentions des gens.", "discern a person’s mood and intentions."),
            Skill.Intimidation => L("impressionner ou menacer quelqu’un pour qu’il obtempère.", "awe or threaten someone into doing what you want."),
            Skill.Investigation => L("retrouver des informations obscures dans des ouvrages ou déduire le fonctionnement des choses à partir d’indices.", "find obscure information in books, or deduce how something works."),
            Skill.Medicine => L("diagnostiquer une maladie ou déterminer les causes de morts récentes.", "diagnose an illness, or determine what killed the recently slain."),
            Skill.Nature => L("se souvenir de détails sur l’environnement, le relief, la faune, la flore et le climat.", "recall lore about terrain, plants, animals, and weather."),
            Skill.Perception => L("par l’intermédiaire d’un ou plusieurs sens, détecter ce qui peut échapper à d’autres.", "using a combination of senses, notice something that’s easy to miss."),
            Skill.Performance => L("jouer la comédie ou de la musique, conter une histoire ou danser.", "act, tell a story, perform music, or dance."),
            Skill.Persuasion => L("convaincre autrui sans le brusquer, en toute sincérité.", "honestly and graciously convince someone of something."),
            Skill.Religion => L("se souvenir de détails sur les dieux, les rituels religieux et les symboles sacrés.", "recall lore about gods, religious rituals, and holy symbols."),
            Skill.SleightOfHand => L("faire les poches, dissimuler un petit objet ou exécuter un tour de passe-passe.", "pick a pocket, conceal a handheld object, or perform legerdemain."),
            Skill.Stealth => L("se soustraire à l’attention en se déplaçant sans faire de bruit et en se cachant.", "escape notice by moving quietly and hiding behind things."),
            Skill.Survival => L("remonter une piste, trouver de la nourriture, s’orienter dans la nature et éviter les dangers sauvages.", "follow tracks, forage, find a trail, or avoid natural hazards."),
            _ => throw new ArgumentOutOfRangeException(nameof(skill)),
        };
        return LocalizedText.Create(l => $"{RulesText.Name(Skills.AbilityOf(skill))[l]}{l.Pick(" : ", ": ")}{use[l]}");
    }

    public static LocalizedText Of(WeaponMastery mastery)
    {
        var effect = mastery switch
        {
            WeaponMastery.Cleave => L("un coup au but permet d’attaquer une seconde créature juste à côté, une fois par tour.", "a hit lets you attack a second creature right beside the first, once per turn."),
            WeaponMastery.Graze => L("une attaque ratée inflige quand même quelques dégâts.", "a missed attack still deals a little damage."),
            WeaponMastery.Nick => L("l’attaque supplémentaire d’une arme légère ne coûte pas l’action Bonus.", "the extra attack of a Light weapon does not cost your Bonus Action."),
            WeaponMastery.Push => LocalizedText.Create(l => l.Pick($"un coup au but repousse la cible de {RulesText.Distance(10, l)}.", $"a hit pushes the target {RulesText.Distance(10, l)} away.")),
            WeaponMastery.Sap => L("la cible touchée a le Désavantage à son prochain jet d’attaque.", "the creature hit has Disadvantage on its next attack roll."),
            WeaponMastery.Slow => LocalizedText.Create(l => l.Pick($"la cible blessée perd {RulesText.Distance(10, l)} de Vitesse.", $"the creature hurt loses {RulesText.Distance(10, l)} of Speed.")),
            WeaponMastery.Topple => L("la cible touchée peut tomber À terre (jet de sauvegarde de Constitution).", "the creature hit may fall Prone (Constitution saving throw)."),
            WeaponMastery.Vex => L("blesser la cible donne l’Avantage à votre prochaine attaque contre elle.", "hurting the target gives you Advantage on your next attack against it."),
            _ => throw new ArgumentOutOfRangeException(nameof(mastery)),
        };
        return LocalizedText.Create(l => $"{RulesText.Name(mastery)[l]}{l.Pick(" : ", ": ")}{effect[l]}");
    }

    /// <summary>How a class plays; null for a class these words do not know.</summary>
    public static LocalizedText? OfClass(string classId) => classId switch
    {
        "barbarian" => L("Un combattant de mêlée très résistant, dont la Rage augmente les dégâts et amortit les coups. Simple à jouer.", "A very tough melee fighter whose Rage raises damage and softens blows. Simple to play."),
        "bard" => L("Un artiste qui lance des sorts, inspire ses compagnons et brille dans les dialogues. Polyvalent.", "A performer who casts spells, inspires companions and shines in conversation. Versatile."),
        "cleric" => L("Un lanceur de sorts divins : soigner, protéger, combattre les morts-vivants. Solide, même en armure.", "A divine spellcaster: healing, protecting, fighting the undead. Sturdy, even in armor."),
        "druid" => L("Un lanceur de sorts de la nature, qui peut se changer en bête. Beaucoup d’options à connaître.", "A nature spellcaster who can turn into a beast. Many options to know."),
        "fighter" => L("Un maître des armes et des armures, fiable dans tous les combats. Le plus simple pour débuter.", "A master of weapons and armor, reliable in every fight. The simplest to begin with."),
        "monk" => L("Un artiste martial rapide et sans armure, qui enchaîne les coups à mains nues.", "A fast, unarmored martial artist who strings unarmed blows together."),
        "paladin" => L("Un guerrier saint en armure, qui frappe fort, soigne et protège ses compagnons.", "A holy warrior in armor who strikes hard, heals and protects companions."),
        "ranger" => L("Un chasseur à l’aise dans la nature, bon à l’arc, avec quelques sorts.", "A hunter at home in the wild, good with a bow, with a few spells."),
        "rogue" => L("Discrétion, serrures et ruse ; en combat, un seul coup, mais bien placé. Fragile au corps à corps.", "Stealth, locks and cunning; in a fight, a single well-placed blow. Fragile in melee."),
        "sorcerer" => L("Un lanceur de sorts à la magie innée : peu de sorts, mais il peut les modifier. Fragile.", "A spellcaster of innate magic: few spells, but able to alter them. Fragile."),
        "warlock" => L("Un lanceur de sorts lié à un protecteur surnaturel : peu d’emplacements de sort, vite récupérés, et un sort mineur d’attaque sans limite.", "A spellcaster bound to an otherworldly patron: few spell slots, quickly regained, and an attack cantrip without limit."),
        "wizard" => L("Le lanceur de sorts au répertoire le plus vaste, consigné dans son grimoire. Puissant, mais très fragile.", "The spellcaster with the widest repertoire, kept in a spellbook. Powerful, but very fragile."),
        _ => null,
    };
}
