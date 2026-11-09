using System.Text.RegularExpressions;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Deterministic checks of the GM's first answer to a player input, for what small models narrate without the action that
/// records it: an item put down or given away (still carried), an item taken back from the place (still there), an NPC who
/// joins or leaves the character. Sent back once as a remark, which the GM may ignore by sending its answer again.
/// Words are matched within a sentence, in either language, case and accents ignored.
/// </summary>
public static partial class ContinuityChecks
{
    private static readonly HashSet<string> DropWords = Set(
        "pose", "poses", "poser", "posez", "repose", "reposer", "reposez", "depose", "deposer", "deposez", "replace", "replacer", "replacez",
        "remets", "remet", "remettre", "remettez", "laisse", "laisser", "laissez", "abandonne", "abandonner", "abandonnez", "place", "placer", "placez",
        "donne", "donner", "donnez", "offre", "offrir", "offrez", "rends", "rendre", "rendez",
        "put", "puts", "places", "drop", "drops", "leave", "leaves", "set", "sets", "lay", "lays", "return", "returns", "give", "gives", "hand", "hands");

    private static readonly HashSet<string> TakeWords = Set(
        "prends", "prend", "prendre", "prenez", "reprends", "reprend", "reprendre", "reprenez", "ramasse", "ramasser", "ramassez",
        "saisis", "saisi", "saisit", "saisir", "saisissez", "recupere", "recuperer", "recuperez", "empoche", "empocher", "emporte", "emporter",
        "take", "takes", "grab", "grabs", "pick", "picks", "retrieve", "retrieves", "collect", "collects");

    private static readonly HashSet<string> FollowWords = Set(
        "suis", "suit", "suivre", "suivez", "suivent", "accompagne", "accompagnes", "accompagner", "accompagnez", "accompagnent",
        "emmene", "emmener", "emmenez", "follow", "follows", "following", "accompany", "accompanies", "join", "joins");

    private static readonly HashSet<string> LeaveWords = Set(
        "renvoie", "renvoi", "renvoies", "renvoyer", "renvoyez", "rentre", "rentrer", "rentrez", "quitte", "quitter", "quittez", "quittent",
        "eloigne", "eloignent", "eloignant", "eloigner", "repart", "repartent", "repartir", "retourne", "retourner", "retournez",
        "congedie", "congedier", "laisse", "laisser", "laissez",
        "send", "sends", "sent", "dismiss", "dismisses", "leave", "leaves", "leaving", "stay", "stays", "home");

    private static readonly HashSet<string> SearchWords = Set(
        "fouille", "fouilles", "fouiller", "fouillez", "cherche", "cherches", "chercher", "cherchez", "examine", "examines", "examiner", "examinez",
        "inspecte", "inspecter", "inspectez", "ouvre", "ouvrir", "ouvrez", "regarde", "regarder", "regardez", "souleve", "soulever", "soulevez",
        "deplace", "deplacer", "deplacez", "palpe", "palper", "sonde", "sonder", "tate", "tater", "explore", "explorer", "explorez",
        "search", "searches", "look", "looks", "examine", "inspect", "inspects", "open", "opens", "check", "checks", "lift", "lifts",
        "move", "moves", "feel", "rummage", "explore", "explores");

    /// <summary>Words of a spot that do not tell it apart ("dans", "derrière"…).</summary>
    private static readonly HashSet<string> SpotWords = Set(
        "dans", "sous", "sur", "derriere", "devant", "pres", "entre", "contre", "fond", "cote", "dessous", "dessus", "interieur",
        "inside", "under", "behind", "near", "between", "against", "into", "onto", "bottom", "side", "beneath", "below", "above");

    /// <summary>
    /// The hidden items of <paramref name="here"/> that the player's input searches for: a sentence with a search word ("je
    /// fouille le coffre") and a word of the item's spot (4 letters or more, prepositions aside). Items only a planned check
    /// reveals are left out.
    /// </summary>
    public static IReadOnlyList<(Location Place, PlacedItem Item)> Searched(string playerInput, Location here)
    {
        var searching = Sentences(playerInput).Where(s => s.Overlaps(SearchWords)).ToList();
        if (searching.Count == 0)
            return [];
        return [.. here.Items
            .Where(i => i.Hidden && !i.CheckOnly && i.Spot is not null)
            .Where(i => Words(i.Spot!).Where(w => w.Length >= 4 && !SpotWords.Contains(w)).ToList() is { Count: > 0 } spot && searching.Any(s => spot.Any(s.Contains)))
            .Select(i => (here, i))];
    }

    /// <summary>Words too common to tell an item apart.</summary>
    private static readonly HashSet<string> CommonWords = Set("les", "des", "une", "the", "and", "aux", "pour", "with", "avec");

    /// <param name="actions">The answer's actions, including those the engine derives from it.</param>
    /// <param name="carried">What the character carries (<see cref="IPlayerCharacter.CarriedItems"/>).</param>
    public static LocalizedText? Missed(string playerInput, GmResponse answer, IReadOnlyList<GmAction> actions, WorldState world,
        IReadOnlyList<LocalizedText> carried)
    {
        var input = Sentences(playerInput);
        var later = (answer.Remaining ?? []).SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        var named = actions.Select(a => a.GetText("item")).OfType<string>().SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        bool Handled(IEnumerable<string> words) => words.Any(named.Contains) || words.Any(later.Contains);

        // An item the player puts down or gives away, still on the sheet.
        foreach (var item in carried)
        {
            var words = ItemWords(item.French).Concat(ItemWords(item.English)).Distinct().ToList();
            if (words.Count > 0 && input.Any(s => s.Overlaps(DropWords) && words.Any(s.Contains)) && !Handled(words))
                return LocalizedText.Create(l => l.Pick(
                    $"le joueur se sépare de « {item[l]} » (posé, replacé, donné…) mais aucune action ne le lui retire : ajoute {WorldActions.LeaveItem} s'il reste dans le lieu, ou l'action des règles qui retire un objet s'il est donné, perdu ou consommé (ou mets-le dans « remaining »). S'il le garde, renvoie ta réponse telle quelle.",
                    $"the player parts with \"{item[l]}\" (put down, put back, given…) but no action takes it away: add {WorldActions.LeaveItem} if it stays at the place, or the rules' action that removes an item if it is given away, lost or used up (or put it in \"remaining\"). If they keep it, send your answer again unchanged."));
        }

        // An item left here that the player takes back.
        if (world.CurrentLocation is { } here)
            foreach (var item in here.Items.Where(i => !i.Hidden && !GmPrompts.IsCarried(world, i)))
            {
                var words = ItemWords(item.Name).ToList();
                if (words.Count > 0 && input.Any(s => s.Overlaps(TakeWords) && words.Any(s.Contains)) && !Handled(words))
                    return LocalizedText.Create(l => l.Pick(
                        $"le joueur reprend « {item.Name} », laissé ici : ajoute {WorldActions.PickUpItem} (ou mets-le dans « remaining »). S'il ne le prend pas, renvoie ta réponse telle quelle.",
                        $"the player takes back \"{item.Name}\", left here: add {WorldActions.PickUpItem} (or put it in \"remaining\"). If they do not take it, send your answer again unchanged."));
            }

        // An NPC who joins or leaves the character, said by the player or narrated.
        var follows = actions.Where(a => a.Type == WorldActions.NpcFollow).Select(a => a.GetText("name")).OfType<string>()
            .Select(world.FindNpc).OfType<Npc>().ToHashSet();
        // Each sentence with the NPCs it names (the prompt's rules: a word of the name, common words aside).
        var sentences = SentenceSplit().Split(playerInput).Concat(SentenceSplit().Split(answer.Narration))
            .Select(s => (Words: Words(s).ToHashSet(StringComparer.Ordinal), Npcs: GmPrompts.Mentioned(world, [s])))
            .Where(s => s.Words.Count > 0)
            .ToList();
        foreach (var npc in world.Npcs.Where(n => n.Met && n.Status == NpcStatus.Alive && !follows.Contains(n)))
        {
            var subject = Fact.NpcSubject(npc.Id);
            var about = sentences.Where(s => s.Npcs.Contains(subject)).Select(s => s.Words).ToList();
            if (about.Count == 0)
                continue;
            if (!npc.Following && about.Any(s => s.Overlaps(FollowWords) && !s.Overlaps(LeaveWords)))
                return LocalizedText.Create(l => l.Pick(
                    $"{npc.Name} accompagne le personnage : ajoute {WorldActions.NpcFollow} (« rejoint le personnage ») pour que le moteur l'emmène avec lui. Sinon, renvoie ta réponse telle quelle.",
                    $"{npc.Name} goes along with the character: add {WorldActions.NpcFollow} (\"joins the character\") so that the engine takes them along. Otherwise, send your answer again unchanged."));
            if (npc.Following && about.Any(s => s.Overlaps(LeaveWords)))
                return LocalizedText.Create(l => l.Pick(
                    $"{npc.Name} quitte le personnage : ajoute {WorldActions.NpcFollow} (« quitte le personnage ») pour que le moteur le laisse ici. S'il reste avec lui, renvoie ta réponse telle quelle.",
                    $"{npc.Name} leaves the character: add {WorldActions.NpcFollow} (\"leaves the character\") so that the engine leaves them here. If they stay with the character, send your answer again unchanged."));
        }
        return null;
    }

    private static IEnumerable<string> ItemWords(string name) => Words(name).Where(w => w.Length >= 3 && !CommonWords.Contains(w));

    private static List<HashSet<string>> Sentences(string text) =>
        [.. SentenceSplit().Split(text).Select(s => Words(s).ToHashSet(StringComparer.Ordinal)).Where(s => s.Count > 0)];

    private static IEnumerable<string> Words(string text) =>
        WordSplit().Split(text).Select(TextKeys.Normalize).Where(w => w.Length > 0);

    private static HashSet<string> Set(params string[] words) => new(words, StringComparer.Ordinal);

    [GeneratedRegex(@"[.!?;\n…]+")]
    private static partial Regex SentenceSplit();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WordSplit();
}
