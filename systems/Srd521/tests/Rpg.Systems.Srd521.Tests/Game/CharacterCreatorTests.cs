using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;
using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Tests.Game;

public sealed class CharacterCreatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-creator-" + Guid.NewGuid().ToString("N"));
    private readonly ICharacterStore _store;
    private readonly ICharacterCreator _creator;

    public CharacterCreatorTests()
    {
        _store = Srd521GameRules.Instance.Characters(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        _creator = _store.Creator!;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    /// <summary>Answers every question with the first acceptable options; <paramref name="pick"/> may force some answers.</summary>
    private List<IReadOnlyList<string>> Complete(Func<CreationQuestion, IReadOnlyList<string>?>? pick = null)
    {
        var answers = new List<IReadOnlyList<string>>();
        for (int guard = 0; guard < 100; guard++)
        {
            var step = _creator.Next(answers);
            Assert.True(step.AnswerIndex <= answers.Count);
            if (step.Question is not { } question)
                return answers;
            if (step.Error is not null)
            {
                // Refused (e.g. a skill obtained twice): try the next options.
                var refused = answers[step.AnswerIndex];
                answers.RemoveRange(step.AnswerIndex, answers.Count - step.AnswerIndex);
                var ids = question.Options.Select(o => o.Id).ToList();
                int start = ids.IndexOf(refused[0]) + 1;
                answers.Add(ids.Skip(start).Take(question.Count).ToList());
                continue;
            }
            answers.Add(pick?.Invoke(question) ?? question.Kind switch
            {
                CreationInputKind.Text => ["Brune"],
                CreationInputKind.Assign => question.Options.Take(question.Values.Count).Select(o => o.Id).ToList(),
                CreationInputKind.Numbers => ["15", "15", "15", "8", "8", "8"],
                _ => question.Options.Take(question.Count).Select(o => o.Id).ToList(),
            });
        }
        throw new InvalidOperationException("The creation never ends.");
    }

    /// <summary>Every class is advised where its scores go, by placing them as by buying them, and its skills.</summary>
    [Theory]
    [InlineData("standard")]
    [InlineData("pointbuy")]
    public void EveryClass_IsAdvised_AndItsAdviceIsAccepted(string method)
    {
        foreach (var @class in Srd521System.Instance.Catalog.Classes.Values)
        {
            var advised = new List<string>();
            var answers = Complete(question =>
            {
                Assert.All(question.Options.Where(_ => question.Kind is CreationInputKind.Assign or CreationInputKind.Numbers), o => Assert.NotNull(o.Tooltip));
                if (question.Options.Any(o => o.Id == @class.Id))
                {
                    Assert.All(question.Options, o => Assert.NotNull(o.Tooltip));
                    return [@class.Id];
                }
                if (question.Options.Any(o => o.Id == method))
                    return [method];
                if (question.Suggested is { } suggested)
                {
                    advised.Add(question.Prompt.English);
                    return suggested;
                }
                return question.Default is { } usual ? [usual] : null;
            });
            var sheet = Assert.IsType<Srd521PlayerCharacter>(_store.Load(_creator.Create(answers).Id)).Sheet;
            Assert.Equal(Pregenerated.OfClass(@class.Id)!.BaseAbilityScores, sheet.BaseAbilityScores);
            Assert.Contains(advised, prompt => prompt.Contains("skill", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void ACharacter_IsCreatedQuestionByQuestion()
    {
        var answers = Complete();

        var final = _creator.Next(answers);
        Assert.Null(final.Question);
        Assert.NotNull(final.Preview);

        var summary = _creator.Create(answers);
        Assert.Equal(("brune", "Brune"), (summary.Id, summary.Name));
        var character = _store.Load("brune");
        Assert.Contains("Brune", character.Describe().French);
        // The last questions: the pronouns, told to the GM, then the origin.
        Assert.Equal(Pronouns.She, new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Find("brune").Pronouns);
        Assert.Contains("Pronoms : elle (accords au féminin).", character.Describe().French);
        Assert.Equal(HeroOriginKind.Native, character.Origin?.Kind);
        Assert.DoesNotContain("Origine", character.Describe().French);
        var refused = _creator.Next([.. answers.SkipLast(2), ["unstated"]]);
        Assert.Equal(answers.Count - 2, refused.AnswerIndex);
        Assert.NotNull(refused.Error);
        Assert.Equal(summary.Id, Assert.Single(_store.List(), c => !c.Pregenerated).Id);
    }

    [Fact]
    public void AnIsekaiHero_IsReincarnatedByDefault_AndTheGmIsTold()
    {
        CreationQuestion? ways = null;
        var answers = Complete(q =>
        {
            if (q.Options.Any(o => o.Id == "isekai"))
                return ["isekai"];
            if (q.Options.Any(o => o.Id == "reincarnated"))
                ways = q;
            return null;
        });
        Assert.Equal("reincarnated", ways!.Default);
        Assert.Equal(["reincarnated", "transported", "summoned"], ways.Options.Select(o => o.Id));

        var hero = _store.Load(_creator.Create(answers).Id);
        Assert.Equal(new HeroOrigin(HeroOriginKind.Reincarnated), hero.Origin);
        Assert.Contains("Origin: Reincarnated from our world.", hero.Describe().English);
        var session = Rpg.Game.GameSession.Create("t", "T", Srd521GameRules.Instance, hero, Language.English, 1, "A town.");
        Assert.Contains("Isekai (reincarnation)", Rpg.Game.GameMaster.GmPrompts.System(session, Srd521GameRules.Instance, hero, []));
    }

    public static TheoryData<string, string, string> Combinations()
    {
        var catalog = Srd521System.Instance.Catalog;
        var data = new TheoryData<string, string, string>();
        foreach (var species in catalog.Species.Keys)
            foreach (var background in catalog.Backgrounds.Keys)
                foreach (var @class in catalog.Classes.Keys)
                    data.Add(species, background, @class);
        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void EveryCombination_CanBeCreated(string species, string background, string @class)
    {
        var answers = Complete(q => q.Section.English switch
        {
            "Species" => [species],
            "Background" => [background],
            "Class" => [@class],
            _ => null,
        });

        var summary = _creator.Create(answers);
        var sheet = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Find(summary.Id);
        Assert.Equal((species, background, @class), (sheet.SpeciesId, sheet.BackgroundId, sheet.ClassId));
        var evaluation = CharacterEvaluator.Evaluate(sheet, Srd521System.Instance.Catalog);
        Assert.Empty(evaluation.Errors);
        Assert.Empty(evaluation.PendingChoices);
    }

    [Fact]
    public void AnInvalidAnswer_IsRefusedWithTheSameQuestion()
    {
        var step = _creator.Next([["Brune"], ["dragon"]]);

        Assert.Equal(1, step.AnswerIndex);
        Assert.Equal("Espèce", step.Question!.Section.French);
        Assert.NotNull(step.Error);
        Assert.Throws<LocalizedException>(() => _creator.Create([["Brune"]]));
    }

    [Fact]
    public void PointBuy_ChecksTheBudget()
    {
        List<IReadOnlyList<string>> answers = [["Brune"]];
        for (int i = 0; i < 3; i++)
            answers.Add([_creator.Next(answers).Question!.Options[0].Id]);
        answers.Add(["pointbuy"]);
        Assert.Equal(CreationInputKind.Numbers, _creator.Next(answers).Question!.Kind);

        var step = _creator.Next([.. answers, ["15", "15", "15", "15", "8", "8"]]);
        Assert.Equal("36 points dépensés pour un budget de 27.", step.Error!.French);
        Assert.Equal(answers.Count, step.AnswerIndex);
    }

    [Fact]
    public void RandomGeneration_IsReplayedIdentically()
    {
        List<IReadOnlyList<string>> answers = [["Brune"]];
        for (int i = 0; i < 3; i++)
            answers.Add([_creator.Next(answers).Question!.Options[0].Id]);
        var method = _creator.Next(answers).Question!;
        var roll = method.Options.Single(o => o.Id.StartsWith("roll:")).Id;
        answers.Add([roll]);

        var first = _creator.Next(answers).Question!;
        var second = _creator.Next(answers).Question!;
        Assert.Equal(CreationInputKind.Assign, first.Kind);
        Assert.Equal(first.Values, second.Values);
        Assert.Equal(first.Help!.French, second.Help!.French);
        Assert.StartsWith("Tirages : 4d6kh3", first.Help.French);
    }
}
