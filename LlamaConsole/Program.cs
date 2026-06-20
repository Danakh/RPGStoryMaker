using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.Players;
using StoryMaker.RawData;

var localized = new FrenchLocalizedStrings();

var model = LLMFactory.GetDarkChampionModel();

var world = new World
{
    Name = "Royaume Fantastique",
    Description = "Un monde médiéval fantastique rempli de magie, de dragons, d'elfes et de ruines anciennes."
};

// Human player — wired to console input via the ActionRequested event
var dan = new HumanPlayer("Dan", "un archer humain", "Archer");
dan.ActionRequested += (_, narration) =>
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine($"\n[TON TOUR, Dan]\n{narration}");
    Console.ResetColor();
    Console.Write("Action > ");
    dan.SubmitAction(Console.ReadLine() ?? "je reste immobile");
};

// Agent player
var roxy = new AgentPlayer(
    new CharacterData { Name = "Roxy", Description = "une guerrière renarde femelle", Class = "Guerrière" },
    model, localized);

var players = new List<Player> { dan, roxy };
var narrator = new Narrator(world, players, model, localized);
var coordinator = new Coordinator(world, narrator, players, localized);

Console.WriteLine("=== RPGStoryMaker ===");
Console.WriteLine("Commandes : [Entrée] continuer  |  /end : terminer la scène rapidement  |  /quit : quitter\n");

// Start with an exploration scene
string opening = await coordinator.StartScene(SceneType.Exploration, "Le début de l'aventure");
PrintNarration(opening, coordinator.CurrentScene!);

while (true)
{
    Console.Write("\n> ");
    string input = (Console.ReadLine() ?? "").Trim();

    if (input.Equals("/quit", StringComparison.OrdinalIgnoreCase))
        break;

    if (input.Equals("/end", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("\n[--- FIN DE SCÈNE RAPIDE ---]");
        var (conclusion, suggestion) = await coordinator.FastEndScene();
        PrintNarration(conclusion, coordinator.CurrentScene!);

        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"\n[SCÈNE SUIVANTE PROPOSÉE : {localized.GetSceneTypeName(suggestion.Type)} — {suggestion.Title}]");
        Console.WriteLine($"  {suggestion.Description}");
        Console.ResetColor();
        Console.Write("Démarrer cette scène ? [O/n] > ");

        if ((Console.ReadLine() ?? "").Trim().ToUpperInvariant() != "N")
        {
            string nextOpening = await coordinator.StartScene(suggestion.Type, suggestion.Title);
            PrintNarration(nextOpening, coordinator.CurrentScene!);
        }
    }
    else
    {
        string turn = await coordinator.NextTurn();
        bool isNarration = coordinator.CurrentScene!.Turns.Last().IsNarration;
        if (isNarration)
            PrintNarration(turn, coordinator.CurrentScene!);
        else
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"  {turn}");
            Console.ResetColor();
        }
    }
}

static void PrintNarration(string text, Scene scene)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.WriteLine($"\n[{scene.Type} — {scene.Title}]");
    Console.ResetColor();
    Console.WriteLine(text);
}
