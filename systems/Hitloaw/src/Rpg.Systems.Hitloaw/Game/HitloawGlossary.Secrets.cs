using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

// What the player may read and nobody in the world knows (RULES.md; docs/SECRETS.md), always marked as such.
public static partial class HitloawGlossary
{
    /// <summary>The heading of what no inhabitant knows, and the filter of the entries that are unknown as a whole.</summary>
    public static readonly LocalizedText Unknown = L("Inconnu des habitants", "Unknown to the inhabitants");

    /// <summary>The subtitle of an entry that is unknown as a whole.</summary>
    private static LocalizedText Hidden(LocalizedText subtitle) => LocalizedText.Create(l => subtitle[l] + l.Pick(" — inconnu des habitants", " — unknown to the inhabitants"));

    /// <summary>The skills only secret jobs have.</summary>
    private static bool IsHidden(SkillDefinition skill) => Holders(skill).All(j => j.Secret);

    /// <summary>Isekai mode as a whole, and the rules written as secret.</summary>
    private static bool IsHidden(RuleDefinition rule) => rule.Secret || rule.Group == RuleGroup.Isekai;

    // ───── Conditions of the jobs ─────

    /// <summary>Those whose condition everybody knows.</summary>
    private static bool IsConditionKnown(JobDefinition job) => job.Id is "villager" or "outlaw" or "village-chief";

    private static LocalizedText Condition(JobDefinition job)
    {
        var parts = new List<LocalizedText>();
        parts.AddRange((job.Unlock.Levels ?? new Dictionary<string, int>()).Select(x => LocalizedText.Create(l => l.Pick($"{Content.Job(x.Key).Name[l]} de niveau {x.Value}", $"{Content.Job(x.Key).Name[l]} level {x.Value}"))));
        parts.AddRange((job.Unlock.Deeds ?? []).Select(Deed));
        if (job.Unlock.Jobs is { } count)
            parts.Add(L($"avoir débloqué {count} classes différentes", $"having unlocked {count} different jobs"));
        return parts.Count == 0 ? L("Aucune : tout le monde l'a à la naissance.", "None: everyone has it from birth.")
            : LocalizedText.Create(l => string.Join(l.Pick(" ; ", "; "), parts.Select(p => p[l])) is var text ? char.ToUpperInvariant(text[0]) + text[1..] + "." : "");
    }

    private static LocalizedText Deed(string deed) => deed switch
    {
        Deeds.Labyrinth => L("entrer dans un labyrinthe", "entering a labyrinth"),
        Deeds.Fight => L("s'être battu", "having fought"),
        Deeds.SwordFight => L("s'être battu à l'épée", "having fought with a sword"),
        Deeds.BarehandedKill => L("achever un monstre à mains nues", "finishing off a monster bare-handed"),
        Deeds.Sale => L("vendre quelque chose", "selling something"),
        Deeds.Harvest => L("travailler la terre et récolter", "working the land and harvesting"),
        Deeds.RemedyPlant => L("cueillir une plante à remède, ou en préparer une", "picking a remedy plant, or preparing one"),
        Deeds.Combination => L("mêler deux substances (du savon suffit)", "mixing two substances (soap is enough)"),
        Deeds.StolenItem => L("prendre ou porter ce qui a été volé", "taking or wearing what was stolen"),
        Deeds.AttackMagic => L("avoir usé une fois de magie d'attaque, celle d'un orbe de ruine comprise", "having used attack magic once, that of a ruin orb included"),
        Deeds.Enlightenment => L("atteindre l'illumination sous une cascade (test d'Esprit difficile, un essai par jour)", "reaching enlightenment under a waterfall (Hard Spirit check, one try a day)"),
        Deeds.DoubleHit => L("toucher deux monstres d'un seul coup de marteau ou de gourdin (balayage)", "hitting two monsters with one swing of a hammer or a club (sweep)"),
        Deeds.LabyrinthKill => L("tuer un monstre dans un labyrinthe", "killing a monster in a labyrinth"),
        Deeds.LoneKill => L("tuer un monstre seul", "killing a monster alone"),
        Deeds.ForestKill => L("tuer une plante ou un insecte", "killing a plant or an insect monster"),
        Deeds.AquaticKill => L("tuer un monstre aquatique", "killing an aquatic monster"),
        Deeds.InnSeason => L("tenir une auberge toute une saison", "running an inn for a whole season"),
        Deeds.Crime => L("tuer ou dépouiller avec violence sans raison légitime ; la classe s'impose d'elle-même", "killing or violently robbing without lawful reason; the job imposes itself"),
        Deeds.Bounty => L("tuer un criminel et toucher la prime de sa carte", "killing a criminal and being paid the bounty for their card"),
        Deeds.PoisonKill => L("tuer un monstre par le poison", "killing a monster with poison"),
        Deeds.Appointed => L("être nommé par un Chevalier", "being appointed by a Knight"),
        Deeds.Pleasures => L("s'abandonner vraiment aux plaisirs de la vie : festin, ivresse, fête jusqu'à l'aube (le MJ décide)", "truly giving oneself up to the pleasures of life: a feast, drunkenness, a celebration until dawn (the GM decides)"),
        Deeds.HeroicFirstFight => L("dans son tout premier vrai combat, sauver au péril de sa vie des gens qui ne peuvent pas se défendre", "in one's very first real fight, saving people who cannot defend themselves, at the risk of one's life"),
        Deeds.TamerMercy => L("vaincre 100 monstres d'une même espèce, puis en épargner un qui n'a plus que 5 PV ou moins", "defeating 100 monsters of one species, then sparing one at 5 HP or less"),
        Deeds.ThreeNarrowWins => L("gagner 3 combats avec 1 à 3 PV restants, chacun contre au moins un ennemi de son niveau ou plus", "winning 3 fights with 1 to 3 HP left, each against at least one enemy of one's level or higher"),
        Deeds.GuardianAlone => L("vaincre seul le gardien du cœur d'un labyrinthe", "defeating the heart guardian of a labyrinth alone"),
        Deeds.SparedHeart => L("épargner le cœur du labyrinthe", "sparing the heart of the labyrinth"),
        _ => throw new InvalidOperationException($"No text for the deed \"{deed}\"."),
    };

    private static List<GlossaryItem> SecretsOf(JobDefinition job)
    {
        var lines = new List<GlossaryItem>();
        if (!IsConditionKnown(job))
            lines.Add(new(L("Condition exacte", "Exact condition"), Condition(job)));
        if (job.Dream is { } dream)
            lines.Add(new(L("Rêve", "Dream"), LocalizedText.Create(l => dream[l] + l.Pick(" Un natif le fait la nuit où la condition est remplie ; un héros venu d'ailleurs apprend le nom de la classe.", " A native has it the night the condition is met; a hero from elsewhere learns the name of the job."))));
        if (job.Secret)
            lines.Add(new(L("Comment la prendre", "How to take it"), L("Aucun autel ne la donne : seulement l'Oracle, ou le Réglage de classe d'un héros venu d'ailleurs.", "No altar gives it: only the Oracle, or the Job Setting of a hero from elsewhere.")));
        if (job.HalfExperience)
            lines.Add(new(L("Expérience", "Experience"), L("Cette classe ne reçoit que la moitié des PX.", "This job receives only half of the XP.")));
        if (job.Id is "hero" or "great-hero")
            lines.Add(new(L("Danger", "Danger"), L("La légende réserve la classe de Héros au fondateur de la dynastie : quiconque d'autre la porte est un rebelle, traqué dès que sa carte d'âme est lue.",
                "Legend keeps the Hero job for the founder of the dynasty: anyone else who bears it is a rebel, hunted down as soon as their Soul Card is read.")));
        if (job.Id == "master-blacksmith")
            lines.Add(new(L("Rumeur fausse", "False rumor"), L("On dit que lui seul peut fondre les cartes des monstres les plus forts : tout Forgeron le peut.", "People say that only this job can fuse the cards of the strongest monsters: any Blacksmith can.")));
        return lines;
    }

    // ───── Skills ─────

    /// <summary>The Domain in full (docs/SECRETS.md).</summary>
    private static IReadOnlyList<GlossaryItem> DomainRules { get; } =
    [
        Line(L("Le labyrinthe dont le cœur a été épargné ; un seul à la fois, le dernier. Paix, Passage et Appel demandent que la classe soit active ; la faim, non.", "The labyrinth whose heart was spared; one at a time, the last. Peace, Passage and Call need the job to be active; the hunger does not.")),
        new(L("Paix", "Peace"), L("Ses monstres et ses boss n'attaquent pas le groupe. Attaqués, ils se défendent, et ne laissent ni PX, ni butin, ni charges ; on n'y chasse pas.", "Its monsters and bosses do not attack the party. Attacked, they defend themselves, and leave neither XP, loot nor charges; there is no hunting there.")),
        new(L("Passage", "Passage"), L("La Marche du labyrinthe y mène à tout étage, sans repasser devant les boss.", "Labyrinth Walk leads to any of its floors, without passing the bosses again.")),
        new(L("Appel", "Call"), L("Une fois par jour, sur place, un de ses monstres ordinaires, de votre niveau au plus, vient se battre à vos côtés pour un combat. L'appeler prend une action, et il occupe une des six places.", "Once a day, on the spot, one of its ordinary monsters, of your level at most, comes to fight at your side for one fight. Calling it takes an action, and it fills one of the six places.")),
        new(L("Faim", "Hunger"), L("Chaque saison (90 jours), le cœur réclame 200 charges de pierre de mana par étage, versées sur place. Une saison sans être nourri, il se sert : des gens disparaissent alentour. Une deuxième, il déborde.", "Each season (90 days), the heart claims 200 mana stone charges per floor, poured on the spot. Unfed for a season, it helps itself: people disappear nearby. For a second one, it overflows.")),
        new(L("Danger", "Danger"), L("Si le cœur est détruit, le Domaine est perdu et vous tombez à 1 PV, où que vous soyez. Un noble qui l'apprendrait aurait tout intérêt à le faire détruire.", "If the heart is destroyed, the Domain is lost and you drop to 1 HP, wherever you are. A noble who learned of it would have every reason to have it destroyed.")),
    ];

    // ───── Items ─────

    /// <summary>The card slots, which nobody can see: the most there may be, and how often.</summary>
    private static List<GlossaryItem> SecretsOf(ItemDefinition item)
    {
        var lines = new List<GlossaryItem>();
        if (item.Host is not null)
        {
            var odds = Enumerable.Range(1, 10).GroupBy(item.SlotsOn).OrderBy(g => g.Key).ToList();
            lines.Add(new(L("Emplacements de carte", "Card slots"), item.MaximumCardSlots == 0 ? L("Aucun, jamais : toute fusion échoue.", "None, ever: every fusion fails.")
                : LocalizedText.Create(l => l.Pick($"{item.MaximumCardSlots} au plus. Sur dix objets : ", $"{item.MaximumCardSlots} at most. Out of ten items: ")
                    + string.Join(", ", odds.Select(g => l.Pick($"{g.Count()} {(g.Key == 0 ? "sans emplacement" : $"à {g.Key}")}", $"{g.Count()} with {(g.Key == 0 ? "none" : $"{g.Key}")}"))) + ".")));
        }
        if (item.Id == "ruin-orb")
            lines.Add(new(L("Y survivre", "Surviving it"), L("Une amulette de sacrifice se brise à la place de l'utilisateur. Il a alors usé de magie d'attaque : c'est la condition du Mage, avec Villageois de niveau 5.", "A sacrifice charm breaks in place of its user. They have then used attack magic: it is the condition of the Mage, with Villager level 5.")));
        return lines;
    }
}
