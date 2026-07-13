using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

var localized = new FrenchLocalizedStrings();
var model = LLMFactory.GetDarkChampionModel();

// Sample story for manual testing (not persisted).
var story = new StoryData
{
    Title = "Aventure de test",
    World = new WorldData
    {
        Name = "Royaume Fantastique",
        Description = "Un monde médiéval fantastique rempli de magie, de dragons, d'elfes et de ruines anciennes."
    },
    Protagonist = new CharacterData
    {
        Name = "Dan",
        Occupation = "Archer",
        Motivations = "Prouver sa valeur et protéger les siens.",
        Description = "un archer humain"
    },
    Companions =
    {
        new CharacterData
        {
            Name = "Roxy",
            Occupation = "Guerrière",
            Motivations = "Trouver un adversaire à sa mesure.",
            Description = "une guerrière renarde femelle",
            Traits = { "impulsive", "loyale" }
        }
    },
    SceneTypes = localized.DefaultSceneTypes,
    ProtagonistControlledByHuman = true
};

var engine = new StoryEngine(story, model, localized);

Console.WriteLine("=== RPGStoryMaker ===");
Console.WriteLine("Commandes : [Entrée] continuer  |  /end : abréger la scène  |  /ia : basculer le contrôle du héros  |  /quit : quitter\n");

var opening = await engine.StartStory();
PrintNarration(opening.Content, story);

while (true)
{
    if (engine.IsWaitingForHuman)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"\n[TON TOUR, {story.Protagonist.Name}]");
        Console.ResetColor();
        Console.Write("Action > ");
        string humanInput = (Console.ReadLine() ?? "").Trim();

        if (HandleCommand(humanInput, out bool quit)) { if (quit) break; continue; }

        engine.SubmitHumanAction(string.IsNullOrEmpty(humanInput) ? "je reste immobile" : humanInput);
        continue;
    }

    Console.Write("\n> ");
    string input = (Console.ReadLine() ?? "").Trim();
    if (HandleCommand(input, out bool quitLoop)) { if (quitLoop) break; continue; }

    var turn = await engine.NextTurn();
    if (turn.IsNarration)
        PrintNarration(turn.Content, story);
    else
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  {turn.CharacterName}: {turn.Content}");
        Console.ResetColor();
    }
}

bool HandleCommand(string input, out bool quit)
{
    quit = false;

    if (input.Equals("/quit", StringComparison.OrdinalIgnoreCase))
    {
        quit = true;
        return true;
    }

    if (input.Equals("/ia", StringComparison.OrdinalIgnoreCase))
    {
        engine.SetProtagonistControl(!story.ProtagonistControlledByHuman);
        Console.WriteLine(story.ProtagonistControlledByHuman
            ? "[Le héros est maintenant contrôlé par le joueur]"
            : "[Le héros est maintenant contrôlé par l'IA]");
        return true;
    }

    if (input.Equals("/end", StringComparison.OrdinalIgnoreCase))
    {
        SkipSceneAndProposeNext().GetAwaiter().GetResult();
        return true;
    }

    return false;
}

async Task SkipSceneAndProposeNext()
{
    Console.WriteLine("\n[--- FIN DE SCÈNE ---]");
    var result = await engine.SkipScene();
    PrintNarration(result.Conclusion, story);

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"\n[Résumé archivé : {result.SceneSummary}]");
    foreach (var npc in result.NewCharacters)
        Console.WriteLine($"[Nouveau personnage : {npc.Name} — {npc.Occupation}. Motivations : {npc.Motivations}]");
    if (result.ChapterEnded)
        Console.WriteLine($"[Fin du chapitre — {result.ChapterSummary}]");
    Console.ResetColor();

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine($"\n[SCÈNE SUIVANTE PROPOSÉE : {result.Suggestion.Type} — {result.Suggestion.Title}]");
    Console.WriteLine($"  {result.Suggestion.Description}");
    Console.ResetColor();
    Console.Write("Démarrer cette scène ? [O/n] > ");

    if ((Console.ReadLine() ?? "").Trim().ToUpperInvariant() != "N")
    {
        var nextOpening = await engine.StartNextScene(result.Suggestion.Type, result.Suggestion.Title);
        PrintNarration(nextOpening.Content, story);
    }
}

static void PrintNarration(string text, StoryData story)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.WriteLine($"\n[{story.CurrentChapter?.Title} | {story.CurrentScene?.Type} — {story.CurrentScene?.Title}]");
    Console.ResetColor();
    Console.WriteLine(text);
}
