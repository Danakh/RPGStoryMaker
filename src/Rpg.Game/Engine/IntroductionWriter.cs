using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The people of the hero's introduction (family, summoner), written once before the opening by the author model and added to
/// the world, so that the GM keeps them all along the campaign (<see cref="GameEngineOptions.WriteIntroduction"/>).
/// </summary>
internal sealed class IntroductionWriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// Adds them and tells the GM. Nothing for a hero whose origin was never asked, or who knows nobody here. When the model
    /// fails, the player is warned and the game starts without them. An opening asked again after a failure keeps those written.
    /// </summary>
    public async Task WriteAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!Options.WriteIntroduction || Character.Origin is not { } origin || !IntroductionGenerator.Needed(origin))
            return;
        if (Session.Log.OfType<IntroductionWritten>().LastOrDefault() is not { } written)
        {
            IntroductionGeneration generation;
            try
            {
                generation = await IntroductionGenerator.GenerateAsync(Models.For(ModelRole.Author), Request(origin), cancellationToken: cancellationToken);
            }
            catch (LlmException ex)
            {
                generation = new IntroductionGeneration(null, 0, [ex.Text[Language]]);
            }
            if (generation.Introduction is not { } introduction)
            {
                outputs.Warn(new(
                    $"Les proches de l'introduction n'ont pas pu être écrits ({string.Join(" ; ", generation.Errors.Take(3))}) : le MJ les improvise.",
                    $"The people of the introduction could not be written ({string.Join("; ", generation.Errors.Take(3))}): the GM improvises them."));
                return;
            }
            Log(written = Add(introduction));
        }
        TellGm(Told(origin, written.People));
    }

    private IntroductionRequest Request(HeroOrigin origin)
    {
        var adventures = Session.Setting?.Adventures ?? (Adventure is { } only ? [only] : []);
        return new IntroductionRequest(Character.Name, origin, Session.World, [.. adventures.SelectMany(a => a.Npcs).Select(n => n.Name[Language])],
            IntroductionGenerator.Describe(Session, Character, Adventure), Language);
    }

    private IntroductionWritten Add(Introduction introduction)
    {
        var world = Session.World;
        var names = new List<string>();
        foreach (var person in introduction.People)
        {
            names.Add($"{person.Name} ({person.Tie}{(person.Alive ? "" : ", " + WorldActions.Label(NpcStatus.Dead)[Language])})");
            if (person.Existing is { } known)
            {
                // Their record is the content's: only the tie is new.
                known.Met = true;
                known.Notes.Add(Tie(person));
                continue;
            }
            world.Npcs.Add(new Npc
            {
                Id = WorldState.NewId(person.Name, world.Npcs.Select(n => n.Id)),
                Name = person.Name,
                Description = $"{Tie(person)}. {person.Description}",
                Attitude = person.Attitude,
                LocationId = person.Place?.Id,
                Status = person.Alive ? NpcStatus.Alive : NpcStatus.Dead,
                Secret = person.Secret,
            });
        }
        // Facts of the canon (no chapter, no subject): always in the GM's prompt, even when the people are far away.
        var people = string.Join(", ", names);
        world.Facts.Add(new Fact(Language.Pick($"Liés à {Character.Name} dès le début : {people}.", $"Tied to {Character.Name} from the start: {people}.")));
        if (introduction.Story is { } story)
            world.Facts.Add(new Fact(story));
        return new IntroductionWritten(names);
    }

    private string Tie(IntroductionPerson person) => Language.Pick($"Lien avec {Character.Name} : {person.Tie}", $"Tie to {Character.Name}: {person.Tie}");

    private string Told(HeroOrigin origin, IReadOnlyList<string> people)
    {
        var list = string.Join(", ", people);
        return GmPrompts.EngineTag(Language) + " " + (origin.Kind == HeroOriginKind.Summoned
            ? Language.Pick(
                $"Les personnes de l'invocation existent déjà dans le monde : {list}. Nomme-les ainsi, d'après leur fiche ; n'en invente pas d'autres pour ce rôle.",
                $"The people of the summoning already exist in the world: {list}. Name them so, after their record; invent no one else for that role.")
            : Language.Pick(
                $"La famille du personnage existe déjà dans le monde : {list}. L'ouverture en nomme au moins une personne, en une phrase, d'après sa fiche, sans déplacer la situation de départ ; n'en invente pas d'autre.",
                $"The character's family already exists in the world: {list}. The opening names at least one of them, in one sentence, after their record, without moving the starting situation; invent no other."));
    }
}
