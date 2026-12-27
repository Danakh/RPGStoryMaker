using System.Text.RegularExpressions;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Deterministic checks of the GM's first answer to a player input, for what small models narrate without the action that
/// records it: an item put down or given away (still carried), an item taken back from the place (still there). Sent back once
/// as a remark, which the GM may ignore by sending its answer again. Words are matched within a sentence, in either language,
/// case and accents ignored. An NPC who joins or leaves the character is not looked for in the words: that check was removed on
/// 2026-12-27, two times in three wrong ("Hroth's voice follows you") and mostly obeyed by the GM.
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

    /// <summary>Words of a narration in which the character finds, takes or holds an item.</summary>
    private static readonly HashSet<string> FindWords = Set([.. TakeWords,
        "trouve", "trouves", "trouvez", "trouvons", "retrouve", "retrouves", "retrouvez", "retire", "retires", "retirez", "decouvre", "decouvrez",
        "mains", "tenez", "tiens", "tient", "find", "finds", "found", "discover", "discovers", "hold", "holds", "holding", "hands"]);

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
    /// <param name="leaving">The answer takes the character to another adventure scene or place: what the player means to do
    /// with an item over there waits for the next scene (small models narrate it in the departing answer).</param>
    /// <param name="intents">What the input attempts, by kind: read instead of its words when known.</param>
    public static LocalizedText? Missed(string playerInput, GmResponse answer, IReadOnlyList<GmAction> actions, WorldState world,
        IReadOnlyList<LocalizedText> carried, bool leaving = false, IReadOnlyList<GmIntent>? intents = null)
    {
        var input = Sentences(playerInput);
        var ordered = SentenceSplit().Split(playerInput).Select(t => Words(t).ToList()).Where(t => t.Count > 0).ToList();
        var later = (answer.Remaining ?? []).SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        var named = actions.Select(a => a.GetText("item")).OfType<string>().SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        bool Handled(IEnumerable<string> words) => words.Any(named.Contains) || words.Any(later.Contains);

        // An item the player puts down or gives away, still on the sheet. Not when the player asks someone ("Ask Thorin where
        // he would lay the caltrops", "Proposer à Varek de poser sa lance"): a question or a request is no gesture.
        // With the kinds of the intents, none of this is read in the words: the item named by an intent to part with something.
        bool request = Words(playerInput).Take(2).Any(RequestWords.Contains);
        // Words of NPCs' names do not name an item ("Letter of introduction to Sister Ysolde" and "Give Sister Ysolde the names").
        var npcWords = world.Npcs.SelectMany(n => Words(n.Name)).ToHashSet(StringComparer.Ordinal);
        if (intents is not null)
        {
            foreach (var intent in intents.Where(i => i.Kind == GmIntent.Give))
                if (NamedIn(intent.Text, carried, i => ItemWords(i.French).Concat(ItemWords(i.English)).Except(npcWords)) is { } given
                    && !Handled(ItemWords(given.French).Concat(ItemWords(given.English)).Except(npcWords)))
                    return Parted(given, leaving);
        }
        else foreach (var item in request ? [] : carried)
        {
            var words = ItemWords(item.French).Concat(ItemWords(item.English)).Distinct().Where(w => !npcWords.Contains(w)).ToList();
            // A word of the item that is itself a drop word does not name it ("I set out" is not about the Gaming Set).
            if (words.Count > 0 && ordered.Any(s => Drops(s) && words.Any(w => !DropWords.Contains(w) && NamesItem(s, w))) && !Handled(words))
                return Parted(item, leaving);
        }

        // An item left here that the player takes back.
        if (world.CurrentLocation is { } here)
        {
            var lying = here.Items.Where(i => !i.Hidden && !GmPrompts.IsCarried(world, i)).ToList();
            var taken = intents is not null
                ? intents.Where(i => i.Kind == GmIntent.Take).Select(i => NamedIn(i.Text, lying, item => ItemWords(item.Name))).OfType<PlacedItem>()
                    .FirstOrDefault(item => !Handled(ItemWords(item.Name)))
                : lying.FirstOrDefault(item => ItemWords(item.Name).ToList() is { Count: > 0 } words
                    && input.Any(s => s.Overlaps(TakeWords) && words.Any(s.Contains)) && !Handled(words));
            if (taken is not null)
                return LocalizedText.Create(l => l.Pick(
                    $"le joueur reprend « {taken.Name} », laissé ici : ajoute {WorldActions.PickUpItem} (ou mets-le dans « remaining »). S'il ne le prend pas, renvoie ta réponse telle quelle.",
                    $"the player takes back \"{taken.Name}\", left here: add {WorldActions.PickUpItem} (or put it in \"remaining\"). If they do not take it, send your answer again unchanged."));
        }

        // An item left at another place that the narration has the character find, take or hold here.
        if (world.CurrentLocation is { } current)
        {
            var narrated = Sentences(answer.Narration);
            var held = carried.SelectMany(c => ItemWords(c.French).Concat(ItemWords(c.English))).ToHashSet(StringComparer.Ordinal);
            var present = current.Items.SelectMany(i => ItemWords(i.Name)).ToHashSet(StringComparer.Ordinal);
            foreach (var place in world.Locations.Where(p => p != current))
                foreach (var item in place.Items.Where(i => i.Id is null && !i.Hidden && !GmPrompts.IsCarried(world, i)))
                {
                    var words = ItemWords(item.Name).ToList();
                    if (words.Count == 0 || words.All(held.Contains) || words.All(present.Contains) || Handled(words)
                        || !narrated.Any(s => s.Overlaps(FindWords) && words.All(s.Contains)))
                        continue;
                    var spot = item.Spot is { Length: > 0 } where ? $" ({where})" : "";
                    return LocalizedText.Create(l => l.Pick(
                        $"« {item.Name} » est resté à {place.Name}{spot} et le personnage ne l'a pas : ta narration ne peut pas le lui faire trouver, prendre ou tenir ici. Corrige-la en tenant compte de l'endroit où il est.",
                        $"\"{item.Name}\" was left at {place.Name}{spot} and the character does not have it: your narration cannot have them find, take or hold it here. Correct it, keeping in mind where it is."));
                }
        }
        return null;
    }

    /// <summary>The remark for an item the player parts with, still on the sheet.</summary>
    private static LocalizedText Parted(LocalizedText item, bool leaving) => leaving
        ? LocalizedText.Create(l => l.Pick(
            $"le joueur veut se séparer de « {item[l]} », mais ta réponse emmène le personnage ailleurs : arrête ta narration au départ et mets ce qu'il fera de « {item[l]} » là-bas dans « remaining » (le moteur te donnera ensuite la scène suivante, où tu le raconteras avec l'action qui le lui retire). Ne le pose pas ici (pas de {WorldActions.LeaveItem}), sauf si le joueur dit bien le laisser ici avant de partir. S'il le garde, renvoie ta réponse telle quelle.",
            $"the player means to part with \"{item[l]}\", but your answer takes the character elsewhere: stop your narration at the departure and put what they will do with \"{item[l]}\" over there in \"remaining\" (the engine will then give you the next scene, where you narrate it with the action that takes it away). Do not put it down here (no {WorldActions.LeaveItem}), unless the player does say they leave it here before going. If they keep it, send your answer again unchanged."))
        : LocalizedText.Create(l => l.Pick(
            $"le joueur se sépare de « {item[l]} » (posé, replacé, donné…) mais aucune action ne le lui retire : ajoute {WorldActions.LeaveItem} s'il reste dans le lieu, ou l'action des règles qui retire un objet s'il est donné, perdu ou consommé (ou mets-le dans « remaining »). S'il le garde, renvoie ta réponse telle quelle.",
            $"the player parts with \"{item[l]}\" (put down, put back, given…) but no action takes it away: add {WorldActions.LeaveItem} if it stays at the place, or the rules' action that removes an item if it is given away, lost or used up (or put it in \"remaining\"). If they keep it, send your answer again unchanged."));

    /// <summary>
    /// The item of <paramref name="items"/> that <paramref name="text"/> names best: the most of its words, then the fewest words
    /// left out ("the silver chalice" is the Silver Chalice, neither the Silver Medal nor the Oak-Leaf Chalice). Null: none.
    /// </summary>
    private static T? NamedIn<T>(string text, IEnumerable<T> items, Func<T, IEnumerable<string>> words) where T : class
    {
        var said = Words(text).ToHashSet(StringComparer.Ordinal);
        return items.Select(item => (Item: item, Words: words(item).ToHashSet(StringComparer.Ordinal)))
            .Select(x => (x.Item, Named: x.Words.Count(said.Contains), x.Words.Count))
            .Where(x => x.Named > 0).OrderByDescending(x => x.Named).ThenBy(x => x.Count).Select(x => x.Item).FirstOrDefault();
    }

    /// <summary>Words of a move toward or away from a place (a departure narrated), in either language.</summary>
    public static readonly IReadOnlySet<string> MotionWords = Set(
        "partez", "partir", "pars", "part", "quittez", "quitter", "quitte", "prenez", "prends", "prend", "empruntez", "emprunte", "suivez",
        "marchez", "marche", "montez", "monte", "grimpez", "grimpe", "descendez", "descend", "gagnez", "gagne", "rejoignez", "rejoins",
        "dirigez", "dirige", "avancez", "avance", "filez", "file", "allez", "sortez", "sort", "traversez", "traverse", "entrez", "entre",
        "arrivez", "arrive", "atteignez", "atteint", "retournez", "retourne", "revenez", "reviens", "route", "enfoncez", "enfonce", "approchez",
        "go", "goes", "going", "went", "head", "heads", "heading", "leave", "leaves", "leaving", "left", "set", "walk", "walks", "climb",
        "climbs", "take", "takes", "follow", "follows", "reach", "reaches", "arrive", "arrives", "enter", "enters", "cross", "crosses",
        "return", "returns", "step", "steps", "start", "starts", "march", "descend", "ascend", "way", "out", "off", "toward", "towards");

    /// <summary>First words of an input that asks someone rather than acts, in either language.</summary>
    private static readonly HashSet<string> RequestWords = Set(
        "demander", "demande", "demandez", "proposer", "propose", "proposez", "suggerer", "suggere", "interroger", "interroge",
        "ask", "asks", "suggest", "suggests", "tell", "tells", "urge", "propose");

    /// <summary>Words after a drop word that make it something else ("set to work", "set out", "set off", "hand over" stays a drop).</summary>
    private static readonly HashSet<string> NotDropAfter = Set("to", "out", "off", "about", "up", "forth", "sail");

    /// <summary>The sentence has a drop word that is not part of another phrase ("Set to work on the lock").</summary>
    private static bool Drops(List<string> sentence) =>
        sentence.Select((w, i) => (w, i)).Any(x => DropWords.Contains(x.w) && !(x.i + 1 < sentence.Count && NotDropAfter.Contains(sentence[x.i + 1])));

    /// <summary>Words before a container the item comes out of ("une ration dans votre sac", "a rope from my pack").</summary>
    private static readonly HashSet<string> FromWords = Set("dans", "de", "du", "depuis", "hors", "from", "in", "inside", "out", "of");

    /// <summary>The sentence names the item by <paramref name="word"/>, not as the container something comes out of.</summary>
    private static bool NamesItem(List<string> sentence, string word) =>
        sentence.Select((w, i) => (w, i)).Any(x => x.w == word
            && !(x.i >= 1 && FromWords.Contains(sentence[x.i - 1])) && !(x.i >= 2 && FromWords.Contains(sentence[x.i - 2])));

    /// <summary>The text without its quoted speech (« … », “ … ”, " … "): what the characters say, not what happens.</summary>
    public static string WithoutSpeech(string text) => Speech().Replace(text, " ");

    /// <summary>The text with each quoted speech replaced by <paramref name="marker"/> (a word), to know which sentences hold a line.</summary>
    public static string MarkSpeech(string text, string marker) => Speech().Replace(text, $" {marker} ");

    /// <summary>Words for someone not named: with one of them in the narration, the NPC may be the one it shows.</summary>
    private static readonly HashSet<string> SomeoneWords = Set(
        "homme", "hommes", "femme", "femmes", "fille", "garcon", "enfant", "enfants", "vieil", "vieillard", "vieille", "vieux", "silhouette", "silhouettes",
        "figure", "figures", "forme", "formes", "ombre", "voix", "quelqu", "inconnu", "inconnue", "visage", "visages", "regard", "yeux", "corps",
        "man", "men", "woman", "women", "girl", "boy", "child", "children", "someone", "somebody", "stranger", "strangers", "shape", "shapes",
        "shadow", "shadows", "voice", "voices", "face", "faces", "eyes", "body", "bodies");

    /// <summary>Words of a name or a description that tell nobody apart.</summary>
    private static readonly HashSet<string> FillerWords = Set(
        "les", "des", "une", "aux", "est", "qui", "que", "par", "sur", "son", "ses", "dans", "avec", "pour", "sans", "vers", "chez", "sous", "sont",
        "etait", "etre", "avoir", "leur", "leurs", "cette", "comme", "dont", "elle", "lui", "tres", "plus", "vieux", "the", "and", "was", "has", "for",
        "its", "out", "from", "with", "that", "this", "into", "have", "been", "were", "their", "without", "like", "who", "his", "her", "him", "very", "old");

    /// <summary>Below this many words, a narration sets no scene: nobody is missing from it.</summary>
    private const int SceneWords = 30;

    /// <summary>
    /// An NPC introduced with create_npc whom the narration does not show at all: the player learns of them from the engine's
    /// line only (Aliénor Dormoy, the spirit of the haunted cellar, 2026-12-24). About half of the NPCs are rightly shown
    /// without their name ("a dwarf with grey braids"), so this only speaks when nobody in the narration could be them: no
    /// word of their name, no speech, no word for someone, none of the first words of their description (what they are) and at
    /// most two of the others. On the 1455 introductions of the saved games of that day: 16 caught.
    /// </summary>
    public static LocalizedText? UnseenNpc(GmResponse answer, WorldState world)
    {
        if (answer.Narration.IndexOfAny(['«', '“', '"']) >= 0)
            return null;
        var words = Words(answer.Narration).ToList();
        if (words.Count < SceneWords || words.Any(SomeoneWords.Contains))
            return null;
        var told = Stems(answer.Narration).ToHashSet(StringComparer.Ordinal);
        foreach (var action in answer.Actions.Where(a => a.Type == WorldActions.CreateNpc))
        {
            if (action.GetText("name") is not { } name || world.FindNpc(name) is { Met: true } || Stems(name).Any(told.Contains))
                continue;
            var traits = Stems(action.GetText("description") ?? "").Distinct().ToList();
            if (traits.Take(3).Any(told.Contains) || traits.Count(told.Contains) > 2)
                continue;
            return LocalizedText.Create(l => l.Pick(
                $"create_npc fait entrer {name} en scène, mais ta narration ne montre personne : le joueur ne saurait pas que ce PNJ est là. Réécris la narration en y montrant {name} (ce que le personnage en voit ou en entend, sans donner son nom s'il ne peut pas le connaître), ou retire create_npc si ce PNJ n'apparaît que plus tard. Si ta narration le montre déjà, renvoie ta réponse telle quelle.",
                $"create_npc brings {name} on stage, but your narration shows nobody: the player would not know this NPC is there. Rewrite the narration so that it shows {name} (what the character sees or hears of them, without giving their name if the character cannot know it), or remove create_npc if this NPC only appears later. If your narration already shows them, send your answer again unchanged."));
        }
        return null;
    }

    /// <summary>Verbs of someone who vanishes, in the present tense of a narration; the French reflexive ones follow "s" or "se".</summary>
    private static readonly HashSet<string> VanishWords = Set("disparait", "fades", "vanishes", "dissolves", "disappears");
    private static readonly HashSet<string> ReflexiveVanishWords = Set("efface", "dissipe", "evapore");

    private static readonly HashSet<string> VanishPronouns = Set("il", "elle", "he", "she");

    /// <summary>What a spirit is called when it is not named.</summary>
    private static readonly HashSet<string> SpiritWords = Set("silhouette", "esprit", "fantome", "spectre", "apparition", "spirit", "ghost", "specter", "figure");

    /// <summary>Words that may stand around a name or a spirit's word without changing who it is ("la silhouette pâle d'Aliénor").</summary>
    private static readonly HashSet<string> SubjectFillers = Set("l", "la", "le", "d", "de", "du", "the", "of", "pale");

    private static readonly HashSet<string> LeadWords = Set("puis", "et", "alors", "enfin", "then", "and", "finally");

    /// <summary>After the verb: gone out of sight or stepping aside ("disparaît derrière un rideau", "s'efface pour vous laisser passer").</summary>
    private static readonly HashSet<string> OutOfSightWords = Set(
        "dans", "derriere", "par", "au", "aux", "a", "sous", "vers", "pour", "devant", "chez", "en",
        "in", "into", "behind", "through", "under", "around", "beyond", "down", "up", "beneath", "inside", "out", "to");

    /// <summary>What a spirit fades into: gone, not only out of sight.</summary>
    private static readonly HashSet<string> ThinAirWords = Set("air", "brume", "neant", "mur", "pierre", "mist", "nothing", "nothingness", "wall", "stone");

    /// <summary>
    /// An NPC who is here and whom the narration makes vanish ("Puis elle s'efface."), while no update_npc says so: for the
    /// engine they still stand there (Aliénor Dormoy laid to rest, 2026-12-25). Only when the NPC is the very subject of the
    /// verb (not their smile) and nothing says where they go: 1 of the 19 such verbs in 1212 saved answers.
    /// </summary>
    public static LocalizedText? VanishedNpc(GmResponse answer, WorldState world)
    {
        var here = world.Npcs.Where(n => n is { Status: NpcStatus.Alive, Met: true, Following: false, Companion: false }
            && n.LocationId is { } at && at == world.CurrentLocationId).ToList();
        if (here.Count == 0)
            return null;
        var narration = WithoutSpeech(answer.Narration);
        var told = Words(narration).ToHashSet(StringComparer.Ordinal);
        var named = here.Where(n => NameWords(n).Any(told.Contains)).ToList();
        // Not named: whoever is alone here.
        var only = named.Count == 1 ? named[0] : named.Count == 0 && here.Count == 1 ? here[0] : null;
        foreach (var clause in ClauseSplit().Split(narration))
        {
            var words = Words(clause).SkipWhile(LeadWords.Contains).ToList();
            int verb = words.FindIndex(w => VanishWords.Contains(w) || ReflexiveVanishWords.Contains(w));
            if (verb < 1)
                continue;
            int end = verb;
            if (ReflexiveVanishWords.Contains(words[verb]) && words[--end] is not ("s" or "se") || end == 0)
                continue;
            if (verb + 1 < words.Count && OutOfSightWords.Contains(words[verb + 1]) && !words.Skip(verb + 2).Take(3).Any(ThinAirWords.Contains))
                continue;
            var subject = words.Take(end).ToList();
            var npc = subject.Count == 1 && VanishPronouns.Contains(subject[0]) ? named.Count == 1 ? only : null
                : here.FirstOrDefault(n => NameWords(n).Any(subject.Contains) && IsSubject(subject, n))
                    ?? (only is not null && subject.Any(SpiritWords.Contains) && IsSubject(subject, only) ? only : null);
            if (npc is null || answer.Actions.Any(a => a.Type == WorldActions.UpdateNpc && a.GetText("name") is { } name && world.FindNpc(name) == npc))
                continue;
            return LocalizedText.Create(l => l.Pick(
                $"ta narration fait disparaître {npc.Name}, mais aucune action ne le dit : pour le moteur, ce PNJ est toujours ici. S'il n'est plus là pour de bon (esprit apaisé, être dissipé), ajoute {WorldActions.UpdateNpc} pour {npc.Name} avec le statut « {WorldActions.Label(NpcStatus.Missing)[l]} » et, dans la note, ce qui lui est arrivé. S'il ne fait que s'écarter ou sortir de la vue, renvoie ta réponse telle quelle.",
                $"your narration makes {npc.Name} vanish, but no action says so: for the engine, this NPC is still here. If they are gone for good (a spirit laid to rest, a being dispelled), add {WorldActions.UpdateNpc} for {npc.Name} with the status \"{WorldActions.Label(NpcStatus.Missing)[l]}\" and, in the note, what became of them. If they only step aside or out of sight, send your answer again unchanged."));
        }
        return null;

        static IEnumerable<string> NameWords(Npc npc) => Words(npc.Name).Where(w => w.Length >= 3 && !FillerWords.Contains(w));

        static bool IsSubject(List<string> subject, Npc npc) =>
            subject.All(w => SubjectFillers.Contains(w) || SpiritWords.Contains(w) || Words(npc.Name).Contains(w));
    }

    /// <summary>The words of a text that tell something apart, by their first five letters.</summary>
    private static IEnumerable<string> Stems(string text) =>
        Words(text).Where(w => w.Length >= 3 && !FillerWords.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w);

    private static IEnumerable<string> ItemWords(string name) => Words(name).Where(w => w.Length >= 3 && !CommonWords.Contains(w));

    private static List<HashSet<string>> Sentences(string text) =>
        [.. SentenceSplit().Split(text).Select(s => Words(s).ToHashSet(StringComparer.Ordinal)).Where(s => s.Count > 0)];

    private static IEnumerable<string> Words(string text) =>
        TextKeys.Words(text);

    private static HashSet<string> Set(params string[] words) => new(words, StringComparer.Ordinal);

    [GeneratedRegex("«[^»]*»|“[^”]*”|\"[^\"\\n]*\"")]
    private static partial Regex Speech();

    [GeneratedRegex(@"[.!?;\n…]+")]
    private static partial Regex SentenceSplit();

    [GeneratedRegex(@"[.!?;:,\n…—–]+")]
    private static partial Regex ClauseSplit();
}
