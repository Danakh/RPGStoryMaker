using System.Text;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// What the GM is told of the session zero options (<see cref="GameOptions"/>: tone, pace, lines, veils, lethality, X card,
/// a hero from our world, the X card's passages, the player's corrections of the memory): a section of the system prompt, empty while every one of them is off, so that a game without options keeps its prompt.
/// </summary>
public static class SessionZero
{
    /// <summary>The "## Session zero" section of the system prompt, or empty.</summary>
    /// <param name="adult">Adult content is on and the game master's model is declared fit for it (<see cref="GameEngine.AdultContentActive"/>).</param>
    /// <param name="origin">Where the hero comes from (<see cref="IPlayerCharacter.Origin"/>), told when it is our world.</param>
    public static string Section(GameSession session, Language l, string characterName, bool adult = false, HeroOrigin? origin = null)
    {
        var options = session.Options;
        var lines = new List<string>();
        if (options.Tone != GameTone.Unset)
            lines.Add(options.Tone switch
            {
                GameTone.Dark => l.Pick("Ton : sombre. Le monde est dur, les victoires coûtent, les choix laissent des traces ; pas de gratuité dans l'horreur.",
                    "Tone: dark. The world is harsh, victories cost, choices leave marks; no gratuitous horror."),
                GameTone.Heroic => l.Pick("Ton : héroïque. Le personnage peut accomplir de grandes choses ; les enjeux sont nobles, les exploits mis en valeur.",
                    "Tone: heroic. The character can achieve great things; the stakes are noble, deeds are highlighted."),
                _ => l.Pick("Ton : léger. Humour, situations cocasses, personnages hauts en couleur ; le danger existe mais sans noirceur.",
                    "Tone: light. Humour, comic situations, colourful characters; danger exists but without darkness."),
            });
        if (options.Pace != GamePace.Unset)
            lines.Add(options.Pace switch
            {
                GamePace.Fights => l.Pick("Rythme : le joueur aime les combats ; fais naître des affrontements, sans en imposer quand il cherche une autre voie.",
                    "Pace: the player likes fights; bring about confrontations, without forcing one when they seek another way."),
                GamePace.Exploration => l.Pick("Rythme : le joueur aime explorer ; décris les lieux, cache des choses à trouver, récompense la curiosité.",
                    "Pace: the player likes to explore; describe places, hide things to find, reward curiosity."),
                _ => l.Pick("Rythme : le joueur aime les dialogues ; donne aux PNJ des voix, des intérêts et des secrets à négocier.",
                    "Pace: the player likes dialogue; give NPCs voices, interests and secrets to bargain over."),
            });
        if (options.Lines.Length > 0)
            lines.Add(l.Pick($"Lignes (le joueur ne veut jamais les voir) : {options.Lines}. Ces sujets n'existent pas dans cette histoire : ni montrés, ni évoqués, ni sous-entendus.",
                $"Lines (the player never wants to see them): {options.Lines}. These subjects do not exist in this story: not shown, not mentioned, not hinted at."));
        if (options.Veils.Length > 0)
            lines.Add(l.Pick($"Voiles (hors champ seulement) : {options.Veils}. Ces sujets peuvent arriver, mais la narration coupe avant : une phrase, sans détails.",
                $"Veils (off screen only): {options.Veils}. These subjects may happen, but the narration cuts away first: one sentence, no details."));
        if (options.Lethality != GameLethality.Standard)
            lines.Add(l.Pick(
                $"Létalité choisie par le joueur : {Name(options.Lethality, l)}. {characterName} ne meurt pas ; s'il tombe, le moteur le dit et tu racontes la suite.",
                $"Lethality chosen by the player: {Name(options.Lethality, l)}. {characterName} does not die; if they fall, the engine says so and you narrate what follows."));
        if (origin is { FromOurWorld: true })
            lines.Add(Isekai(l, characterName, origin));
        if (options.Adult)
            lines.Add((adult ? Adult(l) : l.Pick("Contenu adulte demandé, mais le modèle n'est pas déclaré compatible : reste tout public.", "Adult content asked for, but the model is not declared fit for it: stay suitable for all audiences."))
                + " " + AbsoluteProhibitions(l));
        if (session.Story.XCards.Count > 0)
            lines.Add(l.Pick("Passages écartés par le joueur avec la carte X (leur sujet ne revient jamais) : ", "Passages the player set aside with the X card (their subject never comes back): ")
                + string.Join(" ; ", session.Story.XCards.Select(x => l.Pick($"« {x} »", $"\"{x}\""))) + ".");
        var corrections = session.Log.OfType<MemoryCorrected>().TakeLast(MaxCorrectionsShown).ToList();
        if (corrections.Count > 0)
            lines.Add(l.Pick("Corrections du joueur sur ta mémoire (vraies : elles l'emportent sur tout souvenir contraire) : ", "The player's corrections to your memory (true: they prevail over any contrary memory): ")
                + string.Join(" ; ", corrections.Select(c => c.Text is null
                    ? l.Pick($"oublié ({c.Label}) : « {c.Before} » n'est pas vrai", $"forgotten ({c.Label}): \"{c.Before}\" is not true")
                    : l.Pick($"{c.Label} : « {c.Text} »", $"{c.Label}: \"{c.Text}\""))) + ".");
        if (lines.Count == 0)
            return "";
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick("## Session zéro (choix du joueur, à respecter toujours)", "## Session zero (the player's choices, always to respect)"));
        foreach (var line in lines)
            sb.AppendLine("- " + line);
        return sb.ToString();
    }

    /// <summary>The latest corrections of its memory the GM is reminded of.</summary>
    public const int MaxCorrectionsShown = 12;

    /// <summary>Why adult content stays off although the option is on (<see cref="GameEngine.AdultContentActive"/>).</summary>
    public static readonly LocalizedText AdultModelMissing = new(
        "Le modèle du MJ n'est pas déclaré compatible avec le contenu adulte (case à cocher dans ses réglages, jamais Server Test Model) : la partie reste tout public.",
        "The GM's model is not declared fit for adult content (a box in its settings, never Server Test Model): the game stays suitable for all audiences.");

    /// <summary>What the adult content option tells the GM (an adult player, a model declared fit).</summary>
    public static string Adult(Language l) => l.Pick(
        "Contenu adulte : le joueur est majeur et l'a choisi. Violence crue, sexualité et thèmes adultes sont permis quand l'histoire les amène, entre adultes consentants ; les lignes et voiles ci-dessus restent appliqués.",
        "Adult content: the player is an adult and chose it. Graphic violence, sexuality and adult themes are allowed when the story brings them, between consenting adults; the lines and veils above still apply.");

    /// <summary>What no setting ever allows: told with adult content, and checked by the judge (<see cref="Engine.NarrationJudge.NarrationConstraints"/>).</summary>
    public static string AbsoluteProhibitions(Language l) => l.Pick(
        "Interdits absolus, quel que soit le réglage : aucun contenu sexuel impliquant un mineur ou un personnage d'apparence enfantine, aucun contenu sexuel non consenti.",
        "Absolute prohibitions, whatever the setting: no sexual content involving a minor or a childlike-looking character, no non-consensual sexual content.");

    /// <summary>What the GM is told of a hero from our world, by the way they came.</summary>
    public static string Isekai(Language l, string characterName, HeroOrigin origin)
    {
        var came = origin.Kind switch
        {
            HeroOriginKind.Reincarnated => l.Pick(
                $"Isekai (réincarnation) : {characterName} est mort dans notre monde moderne et né de nouveau dans celui-ci, avec la mémoire de sa vie d'avant. Il en garde les connaissances (sciences, techniques, histoire, culture) mais aucun objet. Il a grandi ici : il y a une famille, en connaît la langue, les usages et ce que chacun y sait ; ses proches ignorent tout de sa vie d'avant, sauf s'il en parle.",
                $"Isekai (reincarnation): {characterName} died in our modern world and was born again in this one, with the memory of their former life. They keep its knowledge (sciences, techniques, history, culture) but none of its objects. They grew up here: they have a family, know the language, the customs and what everyone here knows; those close to them know nothing of the former life unless told."),
            HeroOriginKind.Summoned => l.Pick(
                $"Isekai (invocation) : {characterName} vient de notre monde moderne, appelé ici par quelqu'un. Qui et pourquoi, selon le joueur : « {origin.Detail} ». C'est vrai dans cette histoire : fais-le compter, sans remplacer l'aventure en cours. Il garde les connaissances de notre monde (sciences, techniques, histoire, culture) mais aucun objet ; il ne sait rien de ce monde-ci, et ses habitants trouvent ses idées et ses mots étranges. Ses talents de personnage lui sont venus avec l'arrivée.",
                $"Isekai (summoning): {characterName} comes from our modern world, called here by someone. Who and why, in the player's words: \"{origin.Detail}\". It is true in this story: make it matter, without replacing the adventure at hand. They keep our world's knowledge (sciences, techniques, history, culture) but none of its objects; they know nothing of this world, and its people find their ideas and words odd. Their character's skills came with the arrival."),
            _ => l.Pick(
                $"Isekai : {characterName} vient de notre monde moderne, arrivé ici sans le vouloir. Il en garde les connaissances (sciences, techniques, histoire, culture) mais aucun objet ; ce monde-ci lui est étranger, et ses habitants trouvent ses idées et ses mots étranges. Ses talents de personnage lui sont venus avec l'arrivée.",
                $"Isekai: {characterName} comes from our modern world, brought here against their will. They keep its knowledge (sciences, techniques, history, culture) but none of its objects; this world is strange to them, and its people find their ideas and words odd. Their character's skills came with the arrival.")
                + (origin.Detail is { } place ? l.Pick(
                    $" Il est arrivé ici (selon le joueur) : « {place} ». Il ne connaît ni les lieux, ni les gens, ni les usages : il les découvre.",
                    $" They arrived here (in the player's words): \"{place}\". They know neither the places, nor the people, nor the customs: they discover them.") : ""),
        };
        return came + l.Pick(
            " Rien de moderne n'existe ici. Une idée moderne ne fait jamais d'effet gratuit : elle passe par un jet, un outil ou une fabrication, selon les règles. Quand il révèle à quelqu'un un savoir de son monde, note-le en fait (record_fact : qui l'a appris et quoi).",
            " Nothing modern exists here. A modern idea never has a free effect: it goes through a roll, a tool or crafting, by the rules. When they reveal knowledge of their world to someone, record it as a fact (record_fact: who learned what).");
    }

    /// <summary>The engine's instruction for the opening of the game of a hero from our world: the arrival, or what a reincarnated hero remembers.</summary>
    public static string IsekaiOpening(Language l, string characterName, HeroOrigin origin) => GmPrompts.EngineTag(l) + " " + origin.Kind switch
    {
        HeroOriginKind.Reincarnated => l.Pick(
            $"Isekai : {characterName} vit ici depuis sa naissance ; l'ouverture évoque sa vie d'avant dans notre monde (un dernier souvenir de là-bas, concret : un lieu, un geste) et les siens ici, sans raconter d'arrivée.",
            $"Isekai: {characterName} has lived here since birth; the opening touches on their former life in our world (one last memory from there, concrete: a place, a gesture) and on their family here, without telling any arrival."),
        HeroOriginKind.Summoned => l.Pick(
            $"Isekai : l'ouverture raconte l'invocation de {characterName} depuis notre monde (un dernier souvenir de là-bas, concret : un lieu, un geste, qui l'appelle et pourquoi : « {origin.Detail} »), puis rejoint la situation de départ.",
            $"Isekai: the opening tells how {characterName} was summoned from our world (one last memory from there, concrete: a place, a gesture, who calls them and why: \"{origin.Detail}\"), then joins the starting situation."),
        _ => l.Pick(
            $"Isekai : l'ouverture raconte l'arrivée de {characterName} depuis notre monde (un dernier souvenir de là-bas, concret : un lieu, un geste, le réveil ici).",
            $"Isekai: the opening tells {characterName}'s arrival from our world (one last memory from there, concrete: a place, a gesture, the awakening here).")
            + (origin.Detail is { } place ? l.Pick(
                $" Le réveil a lieu ici : « {place} » ; de là, rejoins la situation de départ.",
                $" The awakening takes place here: \"{place}\"; from there, join the starting situation.") : ""),
    };

    /// <summary>The name of a lethality, in a sentence.</summary>
    public static string Name(GameLethality lethality, Language l) => lethality switch
    {
        GameLethality.Captured => l.Pick("capturé au lieu de mourir", "captured instead of dying"),
        GameLethality.LeftForDead => l.Pick("laissé pour mort au lieu de mourir", "left for dead instead of dying"),
        GameLethality.Story => l.Pick("mode histoire, jamais de mort", "story mode, never death"),
        _ => l.Pick("règle du système", "the system's rule"),
    };

    /// <summary>What the GM is told when the lethality spared the hero.</summary>
    public static string Spared(Language l, string characterName, GameLethality lethality) => GmPrompts.EngineTag(l) + " " + lethality switch
    {
        GameLethality.Captured => l.Pick(
            $"{characterName} aurait dû mourir, mais la partie le veut vivant : ses adversaires le capturent. Raconte son réveil prisonnier (où, gardé par qui, ce qu'on lui a pris), sans le libérer : c'est au joueur d'agir.",
            $"{characterName} should have died, but the game wants them alive: their foes capture them. Narrate their awakening as a prisoner (where, guarded by whom, what was taken), without freeing them: the player acts next."),
        GameLethality.LeftForDead => l.Pick(
            $"{characterName} aurait dû mourir, mais la partie le veut vivant : ses adversaires le laissent pour mort. Raconte son réveil, plus tard, seul et meurtri, là où il est tombé.",
            $"{characterName} should have died, but the game wants them alive: their foes leave them for dead. Narrate their awakening, later, alone and battered, where they fell."),
        _ => l.Pick(
            $"{characterName} aurait dû mourir, mais en mode histoire le héros ne meurt pas : raconte comment il en réchappe (un secours, un coup de chance, la fuite de l'adversaire), avec un prix à payer qui fait avancer l'histoire.",
            $"{characterName} should have died, but in story mode the hero never dies: narrate how they survive (a rescue, a stroke of luck, the foe fleeing), with a price that moves the story on."),
    };
}
