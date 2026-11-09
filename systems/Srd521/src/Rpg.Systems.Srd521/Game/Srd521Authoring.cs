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
    public static LocalizedText Guide(RulesCatalog catalog) => LocalizedText.Create(l =>
    {
        var creatures = string.Join("\n", catalog.Monsters.Values
            .OrderBy(m => m.Experience).ThenBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => l.Pick(
                $"- {m.Id} : {m.Name[l]} ({m.Type[l]}, FP {m.ChallengeRating}, {m.Experience} PX)",
                $"- {m.Id}: {m.Name[l]} ({m.Type[l]}, CR {m.ChallengeRating}, {m.Experience} XP)")));
        var skills = string.Join(", ", Skills.All.Select(s => RulesText.Name(s)[l]));
        var abilities = string.Join(", ", AbilityScores.All.Select(a => RulesText.Name(a)[l]));
        var alone = string.Join(", ", AbilityScores.All.Select(a => Srd521GameRules.AbilityAloneLabel(a)[l]));
        var conditions = string.Join(", ", Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]));
        var consumables = string.Join(", ", catalog.Items.Values.OfType<GearDefinition>().Where(g => g.Use is not null && g.Id != "goodberry").Select(g => g.Name[l]));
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
              test de caractéristique : {"{"} "type": "request_check", "test": "<compétence ou caractéristique seule>", "dc": 5 à 30, "mode": "normal" | "avantage" | "désavantage" {"}"}
              jet de sauvegarde : {"{"} "type": "request_save", "ability": "<caractéristique>", "dc": 5 à 30, "against": "aucun" ou un état, "mode": "normal" {"}"}
              Compétences : {skills}. Caractéristique seule : {alone}. Caractéristiques : {abilities}. États : {conditions}.
              DD : très facile 5, facile 10, moyen 15, difficile 20, très difficile 25, presque impossible 30 (au niveau 1, reste entre 10 et 15).
            - Objets à effet : nomme-les exactement ainsi pour que le moteur applique leurs règles (le joueur les boit ou les lance) : {consumables}.
            - Récompenses : PX (seuils cumulés : 300 PX pour le niveau 2, 900 le 3, 2 700 le 4, 6 500 le 5) ; une aventure fait gagner un niveau à un personnage seul : combats + une récompense prévue ("plannedRewards" ; "grants" : award_xp avec "amount", ou give_money avec "amount" et "currency": "gp") pour chaque objectif atteint, aussi sans combattre (un combat évité rapporte autant que gagné), et une bonne part à la conclusion. Monnaie en po, pa, pc ; objets de l'équipement du SRD ou objets propres à l'histoire.
            """,
            $"""
            System: SRD 5.2.1 (roleplaying game rules under the CC-BY-4.0 license). Use its official English terms.
            - Creatures (an NPC's "creature" field to give it statistics, an encounter foe's "creature") — use only these ids:
            {creatures}
            - Adventure encounters: "foes": [ {"{"} "creature": "<id>", "count": 1 to 10, "distance": "melee" | "near" | "far" {"}"} ] (+ "npc": "<id>" when the foe is an NPC, with "count" 1 — a world NPC with a "creature" keeps the same one). Balance for a lone character (sum of the foes' XP, Low / Moderate / High budgets): {budgets}. Beyond High, the fight is potentially deadly. Always allow another way out (cunning, stealth, negotiation, flight).
            - Planned rolls of an adventure ("roll" of a scene check):
              ability check: {"{"} "type": "request_check", "test": "<skill or ability alone>", "dc": 5 to 30, "mode": "normal" | "advantage" | "disadvantage" {"}"}
              saving throw: {"{"} "type": "request_save", "ability": "<ability>", "dc": 5 to 30, "against": "none" or a condition, "mode": "normal" {"}"}
              Skills: {skills}. Ability alone: {alone}. Abilities: {abilities}. Conditions: {conditions}.
              DC: very easy 5, easy 10, medium 15, hard 20, very hard 25, nearly impossible 30 (at level 1, stay between 10 and 15).
            - Items with an effect: name them exactly so for the engine to apply their rules (the player drinks or throws them): {consumables}.
            - Rewards: XP (cumulative thresholds: 300 XP for level 2, 900 for 3, 2,700 for 4, 6,500 for 5); an adventure makes a lone character gain one level: fights + a planned reward ("plannedRewards"; "grants": award_xp with "amount", or give_money with "amount" and "currency": "gp") for each goal reached, also without fighting (a fight avoided is worth as much as one won), and a good share at the conclusion. Coins in GP, SP, CP; SRD equipment or story items.
            """);
    });
}
