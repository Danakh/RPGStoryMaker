using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>The SRD's part of the guide given to authors of worlds, campaigns and adventures (<see cref="Srd521GameRules.AuthoringGuide"/>).</summary>
internal static class Srd521Authoring
{
    /// <summary>XP of the strongest creatures listed for the people of a campaign: Challenge Rating 5.</summary>
    private const int StrongestListed = 1800;

    /// <summary>What an open campaign needs of the guide (<see cref="Srd521GameRules.CampaignGuide"/>): a creature for its people, its recruits.</summary>
    public static LocalizedText CampaignGuide(RulesCatalog catalog) => LocalizedText.Create(l =>
    {
        var creatures = string.Join("\n", catalog.Monsters.Values.Where(m => !m.Summoned && m.Experience <= StrongestListed)
            .GroupBy(m => m.Experience).OrderBy(g => g.Key)
            .Select(g => $"  {l.Pick("FP", "CR")} {g.First().ChallengeRating}{l.Pick(" : ", ": ")}{string.Join(", ", g.Select(m => m.Id).Order(StringComparer.Ordinal))}"));
        var classes = string.Join(", ", catalog.Classes.Values.Select(c => c.Name[l]));
        return l.Pick(
            $$"""
            Système : SRD 5.2.1. Utilise ses termes officiels en français.
            - "creature" facultatif d'un PNJ, pour lui donner des statistiques s'il peut se battre, uniquement parmi ces ids, par facteur de puissance :
            {{creatures}}
            - "recruit" d'un PNJ : "class" = une classe ({{classes}}) ; "cost" facultatif, le prix de l'embauche : { "type": "take_money", "amount": 10, "currency": "po" }.
            """,
            $$"""
            System: SRD 5.2.1. Use its official English terms.
            - Optional "creature" of an NPC, to give them statistics when they may fight, only among these ids, by Challenge Rating:
            {{creatures}}
            - An NPC's "recruit": "class" = a class ({{classes}}); optional "cost", the price of the hire: { "type": "take_money", "amount": 10, "currency": "gp" }.
            """);
    });

    public static LocalizedText Guide(RulesCatalog catalog) => LocalizedText.Create(l =>
    {
        var creatures = string.Join("\n", catalog.Monsters.Values.Where(m => !m.Summoned)
            .OrderBy(m => m.Experience).ThenBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => l.Pick(
                $"- {m.Id} : {m.Name[l]} ({m.Type[l]}, FP {m.ChallengeRating}, {m.Experience} PX)",
                $"- {m.Id}: {m.Name[l]} ({m.Type[l]}, CR {m.ChallengeRating}, {m.Experience} XP)")));
        var skills = string.Join(", ", Skills.All.Select(s => RulesText.Name(s)[l]));
        var abilities = string.Join(", ", AbilityScores.All.Select(a => RulesText.Name(a)[l]));
        var alone = string.Join(", ", AbilityScores.All.Select(a => Srd521GameRules.AbilityAloneLabel(a)[l]));
        var conditions = string.Join(", ", Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]));
        var damageTypes = string.Join(", ", Enum.GetValues<DamageType>().Select(t => RulesText.Name(t)[l]));
        var consumables = string.Join(", ", catalog.Items.Values.OfType<GearDefinition>().Where(g => g.Use is not (null or ScrollItemUse) && g.Rarity is null && g.Id != "goodberry").Select(g => g.Name[l]));
        // Magic items (rewards, treasures): by rarity, the generated +1 versions in one line.
        var magic = string.Join(" ; ", catalog.Items.Values.Where(i => i.Rarity is { } r && r <= Rarity.Rare && !Characters.MagicItems.IsGenerated(i)).GroupBy(i => i.Rarity!.Value).OrderBy(g => g.Key)
            .Select(g => $"{g.Key}: " + string.Join(", ", g.Select(i => i.Name[l]))));
        var terrains = string.Join(", ", TravelEncounters.Terrains.Select(t => $"{t.Id} ({t.Name[l]})"));
        // Services a merchant sells (a shop's "offers"): the spells by id, with their price.
        var trade = new Srd521Trade(catalog);
        var spellServices = string.Join(", ", trade.Services.Where(v => v.Id.StartsWith(Srd521Trade.SpellPrefix, StringComparison.Ordinal))
            .Select(v => $"{v.Id} ({trade.DescribeMoney(v.Price)[l]})"));
        var budgets = string.Join(l.Pick(" ; ", "; "), Enumerable.Range(1, 5).Select(level =>
        {
            var (low, moderate, high) = ChallengeRatings.BudgetPerCharacter[level - 1];
            return l.Pick($"niveau {level} : {low} / {moderate} / {high} PX", $"level {level}: {low} / {moderate} / {high} XP");
        }));
        return l.Pick(
            $"""
            Système : SRD 5.2.1 (règles de jeu de rôle sous licence CC-BY-4.0). Utilise ses termes officiels en français.
            - Créatures (champ "creature" d'un PNJ pour lui donner des statistiques, "creature" d'un adversaire de rencontre) — utilise uniquement ces ids :
            {creatures}
            - Rencontres d'une aventure : "foes": [ {"{"} "creature": "<id>", "count": 1 à 10, "distance": "melee" | "near" | "far" {"}"} ] (+ "npc": "<id>" quand l'adversaire est un PNJ, avec "count" 1 — un PNJ du monde qui a une "creature" garde la même). Équilibre pour un personnage seul (somme des PX des adversaires, budgets Faible / Modérée / Élevée) : {budgets}. Au-delà d'Élevée, le combat est potentiellement mortel. Prévois toujours une autre issue (ruse, discrétion, négociation, fuite).
            - Jets prévus d'une aventure ("roll" d'un test de scène) :
              test de caractéristique : {"{"} "type": "request_check", "test": "<compétence ou caractéristique seule>", "dc": 5 à 30, "mode": "normal" | "avantage" | "désavantage" {"}"} — un outil (« Outils de voleur ») n'est accepté que si le personnage l'a sur lui : dans une aventure, préférez une compétence (Escamotage pour crocheter)
              jet de sauvegarde : {"{"} "type": "request_save", "ability": "<caractéristique>", "dc": 5 à 30, "against": "aucun" ou un état, "mode": "normal" {"}"}
              danger ou piège déclenché (le moteur lance le JS et les dégâts) : {"{"} "type": "hazard", "damage": "2d10" ou "aucun", "damage_type": "<type de dégâts>", "save": "<caractéristique>" ou "aucun", "dc": 5 à 30, "on_success": "moitié des dégâts" | "aucun effet", "condition": "aucun", "Épuisement" ou un état, "until": "repos court" | "repos long" | "guérison", "targets": "un personnage" | "tout le groupe", "reason": "<le danger>" {"}"} ; un poison du SRD : "poison": "<son nom>" (le moteur applique ses effets ; les autres paramètres sont ignorés) — pièges du SRD aux niveaux 1 à 4 : éboulement 2d10 contondants (Dextérité DD 13, moitié), aiguille empoisonnée 1d10 poison + Empoisonné (Constitution DD 11, moitié, repos court) ; repérer le piège avant est un test prévu à part (Perception ou Investigation).
              Conséquence d'un test raté ("onFailure" d'un test de scène, liste) : un hazard, sans jet de sauvegarde le plus souvent (le test en tient lieu), p. ex. escalade ratée → {"{"} "type": "hazard", "damage": "1d6", "damage_type": "contondants", "save": "aucun", "dc": 10, "on_success": "moitié des dégâts", "condition": "aucun", "until": "repos long", "targets": "un personnage" {"}"} ; un piège non repéré → le hazard du piège avec son JS.
              Types de dégâts : {damageTypes}.
              Compétences : {skills}. Caractéristique seule : {alone}. Caractéristiques : {abilities}. États : {conditions}.
              DD : très facile 5, facile 10, moyen 15, difficile 20, très difficile 25, presque impossible 30 (au niveau 1, reste entre 10 et 15).
            - Objets à effet : nomme-les exactement ainsi pour que le moteur applique leurs règles (le joueur les boit ou les lance) : {consumables}.
            - Objets magiques (récompenses, trésors ; une arme, armure ou un bouclier +1 se nomme « Épée longue +1 », « Cotte de mailles +1 ») : {magic}. Au niveau 1 à 4, plutôt des objets courants et peu courants ; un objet rare est une récompense de fin de campagne.
            - Récompenses : PX (seuils cumulés : 300 PX pour le niveau 2, 900 le 3, 2 700 le 4, 6 500 le 5) ; une aventure fait gagner un niveau à un personnage seul : combats + une récompense prévue ("plannedRewards" ; "grants" : award_xp avec "amount", ou give_money avec "amount" et "currency": "gp") pour chaque objectif atteint, aussi sans combattre (un combat évité rapporte autant que gagné), et une bonne part à la conclusion. Monnaie en po, pa, pc ; objets de l'équipement du SRD ou objets propres à l'histoire.
            - Recrues ("recruit" d'un PNJ, du monde ou d'une aventure) : "class" = le nom d'une classe ; "cost" facultatif = le prix de l'embauche, que le moteur prend au personnage quand la recrue rejoint le groupe (refusée s'il ne peut pas payer) : {"{"} "type": "take_money", "amount": 10, "currency": "po" {"}"} — quelques po au niveau 1, davantage plus loin ; sans "cost", ce qu'elle demande reste dans "terms".
            - Services d'un marchand ("offers" de son "shop", par id ; le moteur prend le prix du SRD et applique l'effet) : séjour à l'auberge par personne et par nuit = le repos long du groupe, "inn-stay-squalid" (7 pc), "inn-stay-poor" (1 pa), "inn-stay-modest" (5 pa), "inn-stay-comfortable" (8 pa), "inn-stay-wealthy" (2 po), "inn-stay-aristocratic" (4 po) ; repas par personne, "meal-squalid" … "meal-aristocratic" (1 pc à 6 pa) ; employés à la journée, "hireling-skilled" (2 po : un batelier, un cocher, un guide — un passage se paie ainsi, le SRD n'ayant pas de tarif de voyage) et "hireling-untrained" (2 pa : un porteur), "messenger" (2 pc par 1,5 km) ; sorts lancés par un PNJ sur un membre (prêtre d'un temple ; jusqu'au niveau 2 dans un village, 3 à 5 dans une ville) : {spellServices}. Un PNJ qui ne vend que des services a "stock": [].
            - Milieux (champ facultatif "terrain" d'un lieu d'un monde, ou d'un lien entre deux lieux) — utilise uniquement ces ids : {terrains}. Le milieu d'un trajet décide de ce qu'on peut y croiser (rencontres en route) ; un lieu à ciel ouvert (tout milieu sauf "underground") suit l'heure : nuit = Ténèbres. Un bâtiment n'a pas de milieu. Un lien "water" se fait en bateau : sa durée ("deux jours") compte des journées entières de navigation, de jour comme de nuit, à bord d'un bateau à voiles (un groupe qui possède un navire plus rapide ou plus lent va à sa vitesse). Le moteur fait trouver son chemin vers un lieu jamais visité (hors route et localité) et chercher de quoi manger chaque soir avec les DD du milieu.
            """,
            $"""
            System: SRD 5.2.1 (roleplaying game rules under the CC-BY-4.0 license). Use its official English terms.
            - Creatures (an NPC's "creature" field to give it statistics, an encounter foe's "creature") — use only these ids:
            {creatures}
            - Adventure encounters: "foes": [ {"{"} "creature": "<id>", "count": 1 to 10, "distance": "melee" | "near" | "far" {"}"} ] (+ "npc": "<id>" when the foe is an NPC, with "count" 1 — a world NPC with a "creature" keeps the same one). Balance for a lone character (sum of the foes' XP, Low / Moderate / High budgets): {budgets}. Beyond High, the fight is potentially deadly. Always allow another way out (cunning, stealth, negotiation, flight).
            - Planned rolls of an adventure ("roll" of a scene check):
              ability check: {"{"} "type": "request_check", "test": "<skill or ability alone>", "dc": 5 to 30, "mode": "normal" | "advantage" | "disadvantage" {"}"} — a tool ("Thieves’ Tools") is only accepted when the character carries it: in an adventure, prefer a skill (Sleight of Hand to pick a lock)
              saving throw: {"{"} "type": "request_save", "ability": "<ability>", "dc": 5 to 30, "against": "none" or a condition, "mode": "normal" {"}"}
              danger or trap set off (the engine rolls the save and the damage): {"{"} "type": "hazard", "damage": "2d10" or "none", "damage_type": "<damage type>", "save": "<ability>" or "none", "dc": 5 to 30, "on_success": "half damage" | "no effect", "condition": "none", "Exhaustion" or a condition, "until": "short rest" | "long rest" | "cure", "targets": "one character" | "the whole party", "reason": "<the danger>" {"}"}; an SRD poison: "poison": "<its name>" (the engine applies its effects; the other parameters are ignored) — SRD traps at levels 1–4: collapsing roof 2d10 Bludgeoning (Dexterity DC 13, half), poisoned needle 1d10 Poison + Poisoned (Constitution DC 11, half, short rest); spotting the trap beforehand is a separate planned check (Perception or Investigation).
              Consequence of a failed check (a scene check's "onFailure", a list): a hazard, most often without a saving throw (the check stands for it), e.g. a failed climb → {"{"} "type": "hazard", "damage": "1d6", "damage_type": "Bludgeoning", "save": "none", "dc": 10, "on_success": "half damage", "condition": "none", "until": "long rest", "targets": "one character" {"}"}; a trap not spotted → the trap's hazard with its save.
              Damage types: {damageTypes}.
              Skills: {skills}. Ability alone: {alone}. Abilities: {abilities}. Conditions: {conditions}.
              DC: very easy 5, easy 10, medium 15, hard 20, very hard 25, nearly impossible 30 (at level 1, stay between 10 and 15).
            - Items with an effect: name them exactly so for the engine to apply their rules (the player drinks or throws them): {consumables}.
            - Magic items (rewards, treasures; a +1 weapon, armor or shield is named "Longsword +1", "Chain Mail +1"): {magic}. At levels 1 to 4, rather common and uncommon items; a rare item is an end-of-campaign reward.
            - Rewards: XP (cumulative thresholds: 300 XP for level 2, 900 for 3, 2,700 for 4, 6,500 for 5); an adventure makes a lone character gain one level: fights + a planned reward ("plannedRewards"; "grants": award_xp with "amount", or give_money with "amount" and "currency": "gp") for each goal reached, also without fighting (a fight avoided is worth as much as one won), and a good share at the conclusion. Coins in GP, SP, CP; SRD equipment or story items.
            - Recruits (an NPC's "recruit", of a world or an adventure): "class" = a class name; optional "cost" = the price of the hire, which the engine takes from the character when the recruit joins the party (refused if they cannot pay): {"{"} "type": "take_money", "amount": 10, "currency": "gp" {"}"} — a few GP at level 1, more later on; without "cost", what they ask stays in "terms".
            - A merchant's services (their "shop"'s "offers", by id; the engine takes the SRD's price and applies the effect): an inn stay per person and per night = the party's long rest, "inn-stay-squalid" (7 CP), "inn-stay-poor" (1 SP), "inn-stay-modest" (5 SP), "inn-stay-comfortable" (8 SP), "inn-stay-wealthy" (2 GP), "inn-stay-aristocratic" (4 GP); a meal per person, "meal-squalid" … "meal-aristocratic" (1 CP to 6 SP); hirelings by the day, "hireling-skilled" (2 GP: a boatman, a coachman, a guide — a passage is paid that way, the SRD having no travel fare) and "hireling-untrained" (2 SP: a porter), "messenger" (2 CP per mile); spells an NPC casts on a member (a temple's priest; up to level 2 in a village, 3 to 5 in a town): {spellServices}. An NPC who only sells services has "stock": [].
            - Terrains (optional "terrain" field of a world's place, or of a link between two places) — only use these ids: {terrains}. The terrain of a journey decides what may be met on the way (travel encounters); a place under the sky (any terrain but "underground") follows the hour: night = Darkness. A building has no terrain. A "water" link is travelled by boat: its time ("two days") counts whole days of sailing, day and night, aboard a Sailing Ship (a party owning a faster or slower vessel goes at its speed). The engine makes the party find its way to a place never visited (off roads and settlements) and forage each evening with the terrain's DCs.
            """);
    });
}
