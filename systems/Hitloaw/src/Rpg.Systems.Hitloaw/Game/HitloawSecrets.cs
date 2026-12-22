using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>The Oracle, dreams and the Jobless's settings (RULES.md, 4.3; docs/SECRETS.md). Nothing here names a secret job before a character holds it.</summary>
public sealed partial class HitloawGameRules
{
    public const string ConsultOracle = "consult_oracle", ChooseSetting = "choose_setting";

    private static IEnumerable<GmActionDefinition> SecretActions(Language l) =>
    [
        new(ConsultOracle, new("Au temple de l'Oracle, et là seulement : on ne choisit pas. Le moteur prélève l'offrande (5 d'or) ; l'Oracle donne la classe à laquelle le personnage est le plus apte. Propose celle que ses actes suggèrent : le moteur décide.",
                "At the Oracle's temple, and only there: one does not choose. The engine takes the offering (5 gold); the Oracle gives the job the character is most suited to. Suggest the one their deeds point to: the engine decides."),
            [new("job", GmSchema.Enum([.. Catalog.Instance.KnownJobs.Select(j => j.Name[l])]), new("La classe que suggèrent ses actes", "The job their deeds point to"), Optional: true)], CompanionsMayAct: true),
        new(ChooseSetting, new("Un personnage qui a ces compétences choisit un effet de groupe (« classe:effet », ex. « warrior:str ») ou une compétence d'une classe qu'il a débloquée ; ni l'un ni l'autre ne change avant une heure.",
                "A character with these skills chooses a party effect (\"job:effect\", e.g. \"warrior:str\") or a skill of a job they unlocked; neither changes for an hour."),
            [
                new("effect", GmSchema.String(), new("« classe:effet », ou rien", "\"job:effect\", or nothing"), Optional: true),
                new("skill", GmSchema.String(), new("L'identifiant de la compétence, ou rien", "The skill's id, or nothing"), Optional: true),
            ], CompanionsMayAct: true),
    ];
}

public sealed partial class HitloawCharacter
{
    /// <summary>The Oracle's offering, in copper.</summary>
    public const int OracleFee = 5 * Terms.CopperPerGold;

    private LocalizedText? ValidateSecret(GmAction action)
    {
        switch (action.Type)
        {
            case HitloawGameRules.ConsultOracle:
                if (action.GetText("job") is { Length: > 0 } named && Content.FindJob(named) is null)
                    return Missing("job");
                return Sheet.Money < OracleFee ? LocalizedText.Create(l => l.Pick($"L'offrande de l'Oracle est de {Terms.Money(OracleFee)[l]} ; {Name} n'a que {Terms.Money(Sheet.Money)[l]}.", $"The Oracle's offering is {Terms.Money(OracleFee)[l]}; {Name} only has {Terms.Money(Sheet.Money)[l]}.")) : null;
            default:
            {
                var stats = Stats;
                string? effect = action.GetText("effect") is { Length: > 0 } e ? e : null, skill = action.GetText("skill") is { Length: > 0 } s ? s : null;
                if (effect is null && skill is null)
                    return Missing("effect");
                if (effect is not null && !stats.Has("effect-setting") || skill is not null && !stats.Has("skill-setting"))
                    return new($"{Name} n'a pas cette compétence.", $"{Name} does not have this skill.");
                if (effect is not null && (effect.Split(':') is not [var job, var key] || Unlocked(job) is not { } source || !source.Effects.ContainsKey(key)))
                    return new($"« {effect} » : ni une classe débloquée par {Name}, ni un de ses effets.", $"\"{effect}\": not a job {Name} unlocked, or not one of its effects.");
                if (skill is not null && !Catalog.Instance.Jobs.Any(j => j.Skills.Contains(skill) && Unlocked(j.Id) is not null) || skill is "skill-setting" or "effect-setting")
                    return new($"« {skill} » : pas une compétence d'une classe débloquée par {Name}.", $"\"{skill}\": not a skill of a job {Name} unlocked.");
                return null;
            }
        }
    }

    /// <summary>A job this character unlocked, by its id; null otherwise, the same answer for a secret job as for an unknown word.</summary>
    private JobDefinition? Unlocked(string id) => Catalog.Instance.Jobs.FirstOrDefault(j => j.Id == id) is { } job && Sheet.HasUnlocked(job) ? job : null;

    private GmActionApplied ApplySecret(GmAction action)
    {
        if (action.Type == HitloawGameRules.ChooseSetting)
        {
            Sheet = Sheet with { ChosenEffect = action.GetText("effect") is { Length: > 0 } e ? e : Sheet.ChosenEffect, ChosenSkill = action.GetText("skill") is { Length: > 0 } s ? s : Sheet.ChosenSkill };
            return new GmActionApplied(new($"{Name} : effet {Sheet.ChosenEffect ?? "-"}, compétence {Sheet.ChosenSkill ?? "-"}.", $"{Name}: effect {Sheet.ChosenEffect ?? "-"}, skill {Sheet.ChosenSkill ?? "-"}."));
        }
        Sheet = Sheet with { Money = Sheet.Money - OracleFee };
        var job = OracleChoice(Content.FindJob(action.GetText("job")));
        if (job is null)
            return new GmActionApplied(new($"L'Oracle se tait : {Name} est déjà ce à quoi il est le plus apte. L'offrande est gardée.", $"The Oracle stays silent: {Name} already is what they are most suited to. The offering is kept."));
        bool unseen = job.Secret;
        Sheet = Sheet.ChangeJob(job);
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"L'Oracle donne à {Name} la classe {job.Name[l]} (niveau {Sheet.Level}).", $"The Oracle gives {Name} the {job.Name[l]} job (level {Sheet.Level}).")),
            unseen ? LocalizedText.Create(l => l.Pick(
                $"Une classe que personne n'a jamais vue : {job.Name[l]}. Compétences : {string.Join(", ", job.Skills.Select(s => Catalog.Instance.Skill(s).Name[l]))}. Qui lit sa carte d'âme s'en étonne."
                    + (job.Id == "hero" ? " Selon la légende, seul le fondateur de la dynastie l'a portée : quiconque d'autre est un rebelle, traqué si sa carte est lue." : ""),
                $"A job nobody has ever seen: {job.Name[l]}. Skills: {string.Join(", ", job.Skills.Select(s => Catalog.Instance.Skill(s).Name[l]))}. Whoever reads their Soul Card is astonished."
                    + (job.Id == "hero" ? " Legend gives it to the founder of the dynasty alone: anyone else who bears it is a rebel, hunted down if their card is read." : ""))) : null);
    }

    /// <summary>A secret job first; else the GM's suggestion when unlocked; else nothing: the job they have is what they are most suited to.</summary>
    private JobDefinition? OracleChoice(JobDefinition? suggested) =>
        Sheet.SecretsUnlocked.FirstOrDefault()
        ?? (suggested is not null && suggested.Id != Sheet.ActiveJob && suggested.Id != "outlaw" && Sheet.HasUnlocked(suggested) ? suggested : null);

    /// <summary>The dreams of secret jobs unlocked since the last night: a clue, never the name. None in isekai mode, where the hero is told the job itself (<see cref="HitloawParty.TakeNews"/>).</summary>
    internal LocalizedText Dream()
    {
        var dreams = Sheet.Isekai ? [] : Sheet.SecretsUnlocked.Where(j => !Sheet.Dreamt.Contains(j.Id) && j.Dream is not null).ToList();
        if (dreams.Count == 0)
            return LocalizedText.Empty;
        Sheet = Sheet with { Dreamt = [.. Sheet.Dreamt, .. dreams.Select(j => j.Id)] };
        return LocalizedText.Create(l => string.Concat(dreams.Select(j => l.Pick($" {Name} fait un rêve étrange : {j.Dream![l]}", $" {Name} has a strange dream: {j.Dream![l]}"))));
    }
}
