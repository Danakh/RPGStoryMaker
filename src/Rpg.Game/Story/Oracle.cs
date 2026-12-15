using System.Text.Json.Serialization;
using Rpg.Core.Dice;
using Rpg.Core.Tables;
using Rpg.Localization;

namespace Rpg.Game.Story;

/// <summary>How likely the player (or the GM) deems the answer "yes" to an oracle question.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OracleLikelihood>))]
public enum OracleLikelihood
{
    VeryUnlikely,
    Unlikely,
    Uncertain,
    Likely,
    VeryLikely,
}

/// <summary>The oracle's answer, from the worst "no" to the best "yes".</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OracleAnswer>))]
public enum OracleAnswer
{
    NoAnd,
    No,
    NoBut,
    YesBut,
    Yes,
    YesAnd,
}

/// <summary>A closed question the player asks the oracle (<see cref="Oracle.TryParse"/>).</summary>
public sealed record OracleQuestion(string Question, OracleLikelihood Likelihood)
{
    /// <summary>The player chose the likelihood ("?=" for uncertain); false for a plain "?", which the GM may judge (<see cref="GameOptions.GmLikelihood"/>).</summary>
    public bool Stated { get; init; } = true;
}

/// <summary>A random event the oracle drew (<see cref="Oracle.DrawEvent"/>): what it bears on, and two words to inspire the GM.</summary>
public sealed record OracleEvent(string Focus, LocalizedText Description, LocalizedText Action, LocalizedText Subject)
{
    public LocalizedText Text => LocalizedText.Create(l => l.Pick(
        $"{Description[l]} (inspiration : {Action[l]} / {Subject[l]})",
        $"{Description[l]} (inspiration: {Action[l]} / {Subject[l]})"));
}

/// <summary>
/// The solo oracle: the player asks a closed question ("Is the guard corrupt?") with a likelihood, the engine answers it
/// with a d100 — yes / no, with "and" and "but" shades at the edges of each band — and the GM narrates with that answer.
/// A double (11, 22… 99) at most the chaos factor's tens also draws a random event the GM weaves in. Generic: no rule system.
/// </summary>
public static class Oracle
{
    /// <summary>An input starting with this character is a question to the oracle.</summary>
    public const char Prefix = '?';

    /// <summary>Lowest, starting and highest chaos factor (<see cref="StoryState.Chaos"/>).</summary>
    public const int MinChaos = 1, DefaultChaos = 5, MaxChaos = 9;

    /// <summary>
    /// Reads an oracle question: "? question" (uncertain, the likelihood not stated), "?= question" (uncertain, stated), "?+ question" (likely), "?++" (very likely), "?-" (unlikely),
    /// "?--" (very unlikely). False when the input does not start with <see cref="Prefix"/> or asks nothing.
    /// </summary>
    public static bool TryParse(string input, out OracleQuestion question)
    {
        question = new OracleQuestion("", OracleLikelihood.Uncertain);
        var text = input.Trim();
        if (text.Length < 2 || text[0] != Prefix)
            return false;
        int index = 1;
        int plus = 0, minus = 0;
        bool even = text[index] == '=';
        if (even)
            index++;
        while (!even && index < text.Length && index <= 2 && text[index] is '+' or '-')
        {
            if (text[index] == '+') plus++; else minus++;
            index++;
        }
        if (plus > 0 && minus > 0)
            return false;
        var asked = text[index..].Trim();
        if (asked.Length == 0)
            return false;
        var likelihood = (plus, minus) switch
        {
            (2, _) => OracleLikelihood.VeryLikely,
            (1, _) => OracleLikelihood.Likely,
            (_, 2) => OracleLikelihood.VeryUnlikely,
            (_, 1) => OracleLikelihood.Unlikely,
            _ => OracleLikelihood.Uncertain,
        };
        question = new OracleQuestion(asked, likelihood) { Stated = even || plus + minus > 0 };
        return true;
    }

    /// <summary>The input that asks <paramref name="question"/> with <paramref name="likelihood"/> (the inverse of <see cref="TryParse"/>).</summary>
    public static string Input(string question, OracleLikelihood likelihood) => likelihood switch
    {
        OracleLikelihood.VeryLikely => "?++ ",
        OracleLikelihood.Likely => "?+ ",
        OracleLikelihood.Unlikely => "?- ",
        OracleLikelihood.VeryUnlikely => "?-- ",
        _ => "?= ",
    } + question.Trim();

    /// <summary>The input that asks <paramref name="question"/> without a likelihood (uncertain, or judged by the GM).</summary>
    public static string Input(string question) => "? " + question.Trim();

    /// <summary>Chances out of 100 of a "yes".</summary>
    public static int Chance(OracleLikelihood likelihood) => likelihood switch
    {
        OracleLikelihood.VeryUnlikely => 10,
        OracleLikelihood.Unlikely => 30,
        OracleLikelihood.Likely => 70,
        OracleLikelihood.VeryLikely => 90,
        _ => 50,
    };

    /// <summary>
    /// The answer for a d100 <paramref name="roll"/>: "yes" up to the chance, "no" above. In each band the fifth nearest an
    /// end is shaded: the lowest rolls give "yes, and", the highest "no, and"; those next to the boundary "yes, but" and "no, but".
    /// </summary>
    public static OracleAnswer Answer(OracleLikelihood likelihood, int roll)
    {
        if (roll is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(roll), roll, "A d100 roll is between 1 and 100.");
        int chance = Chance(likelihood);
        if (roll <= chance)
        {
            int edge = Math.Max(1, chance / 5);
            return roll <= edge ? OracleAnswer.YesAnd : roll > chance - edge ? OracleAnswer.YesBut : OracleAnswer.Yes;
        }
        int no = 100 - chance;
        int noEdge = Math.Max(1, no / 5);
        return roll <= chance + noEdge ? OracleAnswer.NoBut : roll > 100 - noEdge ? OracleAnswer.NoAnd : OracleAnswer.No;
    }

    /// <summary>A double (11, 22… 99) whose digit is at most the chaos factor: a random event happens.</summary>
    public static bool TriggersEvent(int roll, int chaos) => roll is >= 11 and <= 99 && roll % 11 == 0 && roll / 11 <= chaos;

    /// <summary>At the start of a scene, a d10 at most half the chaos factor (rounded down): a random event happens (none at chaos 1).</summary>
    public static bool TriggersSceneEvent(int d10, int chaos) => d10 <= chaos / 2;

    /// <summary>The engine's instruction to the GM for an event drawn at the start of a scene.</summary>
    public static string SceneEventInstruction(Language language, OracleEvent drawn) => language.Pick(
        $"Événement aléatoire tiré par le moteur pour cette nouvelle scène, à faire survenir dès ta prochaine narration, sans contredire les faits établis ni l'aventure écrite : {drawn.Text[language]}.",
        $"Random event drawn by the engine for this new scene, to happen in your next narration, without contradicting established facts or the written adventure: {drawn.Text[language]}.");

    /// <summary>
    /// The chaos factor after a scene: up by one when every roll of the scene succeeded (things go too well for the character:
    /// surprises become likelier), down by one when the failures were at least as many as the successes; within
    /// <see cref="MinChaos"/>..<see cref="MaxChaos"/>. A scene without a roll leaves it as it is.
    /// </summary>
    public static int AdjustChaos(int chaos, int successes, int failures)
    {
        if (successes > 0 && failures == 0)
            chaos++;
        else if (failures > 0 && failures >= successes)
            chaos--;
        return Math.Clamp(chaos, MinChaos, MaxChaos);
    }

    public static LocalizedText Label(OracleLikelihood likelihood) => likelihood switch
    {
        OracleLikelihood.VeryUnlikely => new("très improbable", "very unlikely"),
        OracleLikelihood.Unlikely => new("improbable", "unlikely"),
        OracleLikelihood.Likely => new("probable", "likely"),
        OracleLikelihood.VeryLikely => new("très probable", "very likely"),
        _ => new("incertain", "uncertain"),
    };

    public static LocalizedText Label(OracleAnswer answer) => answer switch
    {
        OracleAnswer.YesAnd => new("Oui, et…", "Yes, and…"),
        OracleAnswer.Yes => new("Oui", "Yes"),
        OracleAnswer.YesBut => new("Oui, mais…", "Yes, but…"),
        OracleAnswer.NoBut => new("Non, mais…", "No, but…"),
        OracleAnswer.No => new("Non", "No"),
        _ => new("Non, et…", "No, and…"),
    };

    /// <summary>What the answer means for the GM's narration.</summary>
    public static LocalizedText Meaning(OracleAnswer answer) => answer switch
    {
        OracleAnswer.YesAnd => new("oui, et même au-delà : la réponse est plus marquée que ce qui était demandé",
            "yes, and even more: the answer goes further than what was asked"),
        OracleAnswer.Yes => new("oui", "yes"),
        OracleAnswer.YesBut => new("oui, mais avec une restriction, un coût ou une complication",
            "yes, but with a restriction, a cost or a complication"),
        OracleAnswer.NoBut => new("non, mais avec une compensation ou une piste partielle",
            "no, but with a compensation or a partial lead"),
        OracleAnswer.No => new("non", "no"),
        _ => new("non, et pire encore : une complication s'y ajoute", "no, and worse: a complication comes with it"),
    };

    /// <summary>What the player sees: the question's answer with the die and the likelihood.</summary>
    public static LocalizedText Note(OracleLikelihood likelihood, int roll, OracleAnswer answer) => LocalizedText.Create(l => l.Pick(
        $"Oracle ({Label(likelihood)[l]}, d100 = {roll}) : {Label(answer)[l]}",
        $"Oracle ({Label(likelihood)[l]}, d100 = {roll}): {Label(answer)[l]}"));

    /// <summary>What the player sees of a random event.</summary>
    public static LocalizedText EventNote(OracleEvent drawn) => LocalizedText.Create(l => l.Pick(
        $"Événement aléatoire : {drawn.Text[l]}", $"Random event: {drawn.Text[l]}"));

    /// <summary>The fact of the world the answer establishes.</summary>
    public static string Fact(Language language, string question, OracleAnswer answer) => language.Pick(
        $"Oracle — « {question} » : {Label(answer)[language]}", $"Oracle — \"{question}\": {Label(answer)[language]}");

    /// <summary>The engine's instruction to the GM, in the game's language: narrate with the answer (and the event).</summary>
    public static string Instruction(Language language, OracleQuestion question, OracleAnswer answer, OracleEvent? drawn)
    {
        var text = language.Pick(
            $"Oracle — le joueur pose une question fermée : « {question.Question} » (jugé {Label(question.Likelihood)[language]}). "
            + $"Le moteur a tranché aux dés, et sa réponse est la vérité du monde : {Label(answer)[language].ToUpperInvariant()} ({Meaning(answer)[language]}). "
            + "Montre cette réponse dans ta narration, par ce que le personnage voit, entend ou apprend ; ne la contredis pas, ne la nuance pas autrement, et ne la tranche pas par un jet. "
            + "Elle est retenue comme un fait.",
            $"Oracle — the player asks a closed question: \"{question.Question}\" (deemed {Label(question.Likelihood)[language]}). "
            + $"The engine decided it with the dice, and its answer is the truth of the world: {Label(answer)[language].ToUpperInvariant()} ({Meaning(answer)[language]}). "
            + "Show this answer in your narration, through what the character sees, hears or learns; do not contradict it, do not shade it otherwise, and do not settle it with a roll. "
            + "It is recorded as a fact.");
        if (drawn is not null)
            text += language.Pick(
                $"\nÉvénement aléatoire tiré par le moteur, à faire survenir dès cette narration, sans contredire les faits établis ni l'aventure écrite : {drawn.Text[language]}.",
                $"\nRandom event drawn by the engine, to happen in this very narration, without contradicting established facts or the written adventure: {drawn.Text[language]}.");
        return text;
    }

    private const string FocusTable = "oracle-event-focus", ActionTable = "oracle-event-action", SubjectTable = "oracle-event-subject";

    /// <summary>Draws a random event with the game's dice: its focus, then an action word and a subject word.</summary>
    public static OracleEvent DrawEvent(IRandomSource random)
    {
        var focus = Tables.Draw(FocusTable, random);
        var action = Tables.Draw(ActionTable, random);
        var subject = Tables.Draw(SubjectTable, random);
        return new OracleEvent(focus.Value!, focus.Text!, action.Text!, subject.Text!);
    }

    /// <summary>The generic tables of random events.</summary>
    public static RandomTableSet<string> Tables { get; } = new([
        new RandomTable<string>
        {
            Id = FocusTable,
            Entries =
            [
                Entry("npcActs", 3, "Un PNJ présent ou connu prend une initiative de son propre chef", "An NPC who is here or known takes an initiative of their own"),
                Entry("threat", 2, "Une menace ou un adversaire se rapproche", "A threat or a foe draws closer"),
                Entry("newNpc", 2, "Un nouveau personnage entre en scène", "A new character enters the scene"),
                Entry("remote", 1, "Quelque chose se produit ailleurs, et la nouvelle en parvient au personnage", "Something happens elsewhere, and word of it reaches the character"),
                Entry("closer", 1, "Un élément rapproche le personnage de son but", "Something brings the character closer to their goal"),
                Entry("obstacle", 1, "Un obstacle se dresse entre le personnage et son but", "An obstacle rises between the character and their goal"),
                Entry("party", 1, "Quelque chose touche le personnage lui-même : son passé, son équipement ou ses compagnons", "Something touches the character themselves: their past, their gear or their companions"),
                Entry("thread", 1, "Un fil laissé en suspens dans l'histoire revient ou se dénoue", "A loose thread of the story comes back or comes undone"),
                Entry("ambiguous", 1, "Un fait étrange et ambigu, dont le sens n'apparaît pas encore", "An odd, ambiguous happening whose meaning is not clear yet"),
            ],
        },
        Words(ActionTable,
            ("trahir", "betray"), ("aider", "help"), ("fuir", "flee"), ("révéler", "reveal"), ("cacher", "hide"), ("attaquer", "attack"),
            ("voler", "steal"), ("avertir", "warn"), ("marchander", "bargain"), ("briser", "break"), ("appeler", "call"), ("suivre", "follow"),
            ("perdre", "lose"), ("retrouver", "find again"), ("promettre", "promise"), ("menacer", "threaten"), ("guérir", "heal"), ("tromper", "deceive"),
            ("protéger", "protect"), ("abandonner", "abandon"), ("célébrer", "celebrate"), ("enfermer", "lock up"), ("libérer", "free"), ("échanger", "trade")),
        Words(SubjectTable,
            ("un secret", "a secret"), ("une dette", "a debt"), ("un inconnu", "a stranger"), ("un animal", "an animal"), ("le temps qu'il fait", "the weather"),
            ("une lettre", "a letter"), ("une rumeur", "a rumor"), ("le feu", "fire"), ("une foule", "a crowd"), ("une relique", "a relic"),
            ("une promesse", "a promise"), ("un garde", "a guard"), ("la route", "the road"), ("un marchand", "a merchant"), ("des vivres", "food"),
            ("de l'argent", "money"), ("une blessure", "a wound"), ("une carte", "a map"), ("une porte", "a door"), ("un chant", "a song"),
            ("un symbole", "a symbol"), ("une perte", "a loss"), ("un vieil ami", "an old friend"), ("l'autorité", "authority")),
    ]);

    private static TableEntry<string> Entry(string id, int weight, string french, string english) =>
        new() { Value = id, Weight = weight, Text = new LocalizedText(french, english) };

    private static RandomTable<string> Words(string id, params (string French, string English)[] words) => new()
    {
        Id = id,
        Entries = [.. words.Select(w => new TableEntry<string> { Value = w.English, Text = new LocalizedText(w.French, w.English) })],
    };
}
