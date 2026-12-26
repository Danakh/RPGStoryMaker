using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>Serializable state of a <see cref="Fight"/> (saved with the game), restored by <see cref="Fight.Restore"/>.</summary>
public sealed record FightState
{
    /// <summary>The command stopped at a Reaction to be asked, to play again from this state; null most of the time.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PendingCommand? Pending { get; init; }

    /// <summary>The player character's sheet (companions' are in their <see cref="CombatantState.Sheet"/>).</summary>
    public required CharacterSheet Sheet { get; init; }
    public required int Round { get; init; }
    public required int TurnIndex { get; init; }
    public required int TurnCounter { get; init; }
    /// <summary>Thief's Reflexes: position in <see cref="Combatants"/> of the player character's extra round 1 turn (the same character as its normal turn); null otherwise.</summary>
    public int? ThiefReflexesExtraIndex { get; init; }
    public CombatOutcome? Outcome { get; init; }
    /// <summary>Every combatant, in initiative order.</summary>
    public required IReadOnlyList<CombatantState> Combatants { get; init; }
    /// <summary>Ids of the enemies in their display order.</summary>
    public required IReadOnlyList<string> EnemyIds { get; init; }
    /// <summary>Ids of the companions in their order of the game; null without companions.</summary>
    public IReadOnlyList<string>? CompanionIds { get; init; }
    /// <summary>Ids of the allies (followers fighting with the party) in their order; null without allies.</summary>
    public IReadOnlyList<string>? AllyIds { get; init; }
    /// <summary>Followers out of the fight who bring a light (<see cref="Fight.Bystanders"/>); null without.</summary>
    public IReadOnlyList<FightAlly>? Bystanders { get; init; }
    public required IReadOnlyList<CombatLogEntry> Log { get; init; }
    /// <summary>The light where the fight happens, before the character's own lights (older saves: bright).</summary>
    public Rpg.Game.World.LightLevel Light { get; init; }
    public bool Sunlight { get; init; }
    public bool Underwater { get; init; }
    /// <summary>The fight happens in a legendary monster's lair (older saves: not in a lair).</summary>
    public bool Lair { get; init; }
    /// <summary>The cover the place offers to creatures out of melee (older saves: none).</summary>
    public FightCover Cover { get; init; }
    /// <summary>Areas left on the ground (Grease, an oil poured); null without.</summary>
    public IReadOnlyList<LingeringArea>? LingeringAreas { get; init; }
    /// <summary>The map and where everyone stands; null for a fight on zones (<see cref="CombatantState.Range"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GridState? Grid { get; init; }
}

public sealed record CombatantState
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required CombatSide Side { get; init; }
    public string? MonsterId { get; init; }
    public string? Npc { get; init; }
    /// <summary>An ally's light source (<see cref="Combatant.LightItemId"/>).</summary>
    public string? LightItemId { get; init; }
    /// <summary>A summoned creature's summoner, key and Concentration spell (<see cref="Combatant.SummonedBy"/>…), and whether it vanished.</summary>
    public string? SummonedBy { get; init; }
    public string? SummonKey { get; init; }
    public string? SummonSpell { get; init; }
    public string? SummonItem { get; init; }
    public bool Vanished { get; init; }
    /// <summary>For a member of the party's side: how many bands it went ahead of the player character (0 with them). An enemy has <see cref="Range"/>.</summary>
    public int Advance { get; init; }
    /// <summary>A rider's mount and whether it acted this turn (<see cref="Combatant.MountId"/>).</summary>
    public string? MountId { get; init; }
    public bool MountActionUsed { get; init; }
    /// <summary>A companion's character sheet (the player character's is <see cref="FightState.Sheet"/>).</summary>
    public CharacterSheet? Sheet { get; init; }
    public CompanionTactics? Tactics { get; init; }
    public int Initiative { get; init; }
    public int InitiativeModifier { get; init; }
    public int HitPoints { get; init; }
    public int MaxHitPoints { get; init; }
    public int TemporaryHitPoints { get; init; }
    public int ArmorClass { get; init; }
    public IReadOnlyList<Condition> Conditions { get; init; } = [];
    public int ExhaustionLevel { get; init; }
    /// <summary>For an enemy: its band from the player character. A member of the party's side has <see cref="Advance"/>.</summary>
    public CombatRange Range { get; init; }
    /// <summary>The band where it stands, whatever its side.</summary>
    internal CombatRange Band => Side == CombatSide.Enemy ? Range : (CombatRange)Advance;
    /// <summary>Left to its tactics by the player (<see cref="Combatant.Delegated"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Delegated { get; init; }
    public bool Dead { get; init; }
    public bool KnockedOut { get; init; }
    public bool Surrendered { get; init; }
    public string? GrappledBy { get; init; }
    public int GrappleDc { get; init; }
    public bool GrappleEscapeDisadvantage { get; init; }
    public int PunchAndGrabTurn { get; init; } = -1;
    public string? HelpedBy { get; init; }
    public int HideDc { get; init; }
    public bool NonLethal { get; init; }
    public bool InfluenceTried { get; init; }
    public bool Readied { get; init; }
    public string? ReadiedOption { get; init; }
    public string? ReadiedTarget { get; init; }
    public bool Studied { get; init; }
    public string? ReadiedSpell { get; init; }
    public Magic.CastCost ReadiedSpellCost { get; init; }
    public int ReadiedSpellSlot { get; init; }
    public string? SwallowedBy { get; init; }
    public int SwallowedRound { get; init; }
    public bool Noticed { get; init; }
    public bool Stable { get; init; }
    public int DeathSaveSuccesses { get; init; }
    public int DeathSaveFailures { get; init; }
    public bool ActionUsed { get; init; }
    public bool BonusActionUsed { get; init; }
    public bool ReactionUsed { get; init; }
    public int MovementLeft { get; init; }
    public bool Disengaged { get; init; }
    public bool Dodging { get; init; }
    public int AttacksLeft { get; init; }
    public IReadOnlyList<string> AttacksMade { get; init; } = [];
    public int SneakAttackTurn { get; init; }
    public int SavageAttackerTurn { get; init; } = -1;
    public int GiantBoonTurn { get; init; } = -1;
    public int LifedrinkerTurn { get; init; } = -1;
    public int GuidedUntilTurn { get; init; } = -1;
    public int SleepStage { get; init; }
    public string? PoisonSleep { get; init; }
    public int SleepDc { get; init; }
    public int HoldDc { get; init; }
    public Condition? HoldCondition { get; init; }
    public Abilities.Ability? HoldAbility { get; init; }
    public Condition? HoldWorsens { get; init; }
    public IReadOnlyList<TimedCondition> TimedConditions { get; init; } = [];
    public IReadOnlyList<LastingCondition> LastingConditions { get; init; } = [];
    public IReadOnlyList<string> ImmuneTo { get; init; } = [];
    public bool RegenerationStopped { get; init; }
    public IReadOnlyList<Hindrance> Hindrances { get; init; } = [];
    public bool Choking { get; init; }
    public int ChokingExhaustion { get; init; }
    public int Shrink { get; init; }
    public int LimbDamage { get; init; }
    public int SeveredLimbs { get; init; }
    public string? Possessing { get; init; }
    public string? Form { get; init; }
    public string? PossessedBy { get; init; }
    public string? SplitFrom { get; init; }
    public string? BecameMonster { get; init; }
    public int SteadyAimTurn { get; init; } = -1;
    public bool SkipTurn { get; init; }
    public string? CharmedBy { get; init; }
    public Definitions.CharmBreak CharmBreak { get; init; }
    public bool Dominated { get; init; }
    public int TurnedUntilRound { get; init; }
    public IReadOnlyList<string> SpellConditions { get; init; } = [];
    public IReadOnlyDictionary<string, int> SpellsCast { get; init; } = new Dictionary<string, int>();
    public string? Concentration { get; init; }
    public string? BlessedBy { get; init; }
    public int SanctuaryDc { get; init; }
    public bool ItemInvisible { get; init; }
    public bool PlayedPipes { get; init; }
    public bool DisplacementSuppressed { get; init; }
    public IReadOnlyList<string>? ThreatenedBy { get; init; }
    public bool ShieldActive { get; init; }
    public int SlotSpentTurn { get; init; } = -1;
    public int ResistanceTurn { get; init; } = -1;
    public int GuardiansTurn { get; init; } = -1;
    public int ConfusedDc { get; init; }
    public int DeadRounds { get; init; }
    public string? HoldDamage { get; init; }
    public Definitions.DamageType? HoldDamageType { get; init; }
    public string? HoldSpell { get; init; }
    public bool HasteActionUsed { get; init; }
    public bool Lethargic { get; init; }
    public bool LethargyActive { get; init; }
    public int FreeRetreatTurn { get; init; } = -1;
    public string? CunningStrike { get; init; }
    public string? CunningStrike2 { get; init; }
    public bool SteadyAimSpeedZero { get; init; }
    public bool Raging { get; init; }
    public int RageKeptTurn { get; init; } = -1;
    public bool Reckless { get; init; }
    public int FrenzyTurn { get; init; } = -1;
    public string? BrutalStrike { get; init; }
    public string? BrutalStrike2 { get; init; }
    public int BrutalStrikeTurn { get; init; } = -1;
    public string? TacticalMaster { get; init; }
    public string? HamstrungBy { get; init; }
    public bool QuiveringPalmPending { get; init; }
    public string? QuiveringPalmTargetId { get; init; }
    public int MonkSuperiorDefenseUntilRound { get; init; }
    public string? PendingSmite { get; init; }
    public int? PendingSmiteSlot { get; init; }
    public string? SearingDice { get; init; }
    public int SearingDc { get; init; }
    public bool Shining { get; init; }
    public string? ReadiedHit { get; init; }
    public int WoundDc { get; init; }
    public bool Withered { get; init; }
    public IReadOnlyList<DelayedDamage>? DelayedDamage { get; init; }
    public bool Burning { get; init; }
    public int OiledUntilRound { get; init; }
    public bool SacredWeapon { get; init; }
    public bool Marked { get; init; }
    public bool Hexed { get; init; }
    public string? EnsnaredDice { get; init; }
    public int ColossusTurn { get; init; } = -1;
    public int HordeTurn { get; init; } = -1;
    public bool StunPending { get; init; }
    public int StunTurn { get; init; } = -1;
    public bool PendingHurl { get; init; }
    public int HurlTurn { get; init; } = -1;
    /// <summary>Older saves: stunned by the player character (now <see cref="StunnedBy"/>).</summary>
    public bool StunnedByPlayer { get; init; }
    public string? StunnedBy { get; init; }
    public string? ConcentrationBy { get; init; }
    public bool Staggered { get; init; }
    public bool InnateSorcery { get; init; }
    public string? WildShapeForm { get; init; }
    public bool ExtendedConcentration { get; init; }
    public bool Fleeing { get; init; }
    public bool Fled { get; init; }
    public bool MoraleChecked { get; init; }
    public bool Routed { get; init; }
    public bool SurgeUsed { get; init; }
    public bool CleaveUsed { get; init; }
    public bool NickUsed { get; init; }
    public bool FreeInteractionUsed { get; init; }
    public int AttackManipulations { get; init; }
    public bool LightExtraAttackUsed { get; init; }
    public string? LightAttackItemId { get; init; }
    public string? VexTargetId { get; init; }
    public int VexTurns { get; init; }
    public string? SappedBy { get; init; }
    public string? SlowedBy { get; init; }
    public int AbjuredUntilRound { get; init; }
    public IReadOnlyList<string> DefenseMarks { get; init; } = [];
    public int NaturesSanctuaryUntilRound { get; init; }
    public bool SmiteOfProtectionActive { get; init; }
    public int SuperiorPreyTurn { get; init; } = -1;
    public int SuperiorDefenseTurn { get; init; } = -1;
    public Definitions.DamageType? SuperiorDefenseType { get; init; }
    public int NaturesVeilUntilRound { get; init; }
    public string? StudiedTargetId { get; init; }
    public int StudiedTurns { get; init; }
    public string? StaggeringBlowBy { get; init; }
    public bool StaggeringBlowDisadvantage { get; init; }
    public string? SunderingBlowBy { get; init; }
    public bool DazedPending { get; init; }
    public bool Dazed { get; init; }
    public bool DragonWingsActive { get; init; }
    public int PeerlessAimTurn { get; init; } = -1;
    public bool NightSpiritHiding { get; init; }
    public bool HolyNimbusActive { get; init; }
    public int ArcaneApotheosisTurn { get; init; } = -1;

    internal static CombatantState From(Combatant c, CombatRange band) => new()
    {
        Id = c.Id, Name = c.Name, Side = c.Side, MonsterId = c.Monster?.Id, Npc = c.Npc, LightItemId = c.LightItemId,
        SummonedBy = c.SummonedBy, SummonKey = c.SummonKey, SummonSpell = c.SummonSpell, SummonItem = c.SummonItem, Vanished = c.Vanished,
        Sheet = c.IsCompanion ? c.Sheet : null, Tactics = c.Tactics,
        Initiative = c.Initiative, InitiativeModifier = c.InitiativeModifier,
        HitPoints = c.HitPoints, MaxHitPoints = c.MaxHitPoints, TemporaryHitPoints = c.TemporaryHitPoints, ArmorClass = c.ArmorClass,
        Conditions = c.Conditions.Active.Order().ToList(), ExhaustionLevel = c.Conditions.ExhaustionLevel,
        Range = c.IsEnemy ? band : CombatRange.Near, Advance = c.IsEnemy ? 0 : (int)band, MountId = c.MountId, MountActionUsed = c.MountActionUsed, Delegated = c.Delegated, Dead = c.Dead, Stable = c.Stable, DeathSaveSuccesses = c.DeathSaveSuccesses, DeathSaveFailures = c.DeathSaveFailures,
        ActionUsed = c.ActionUsed, BonusActionUsed = c.BonusActionUsed, ReactionUsed = c.ReactionUsed, MovementLeft = c.MovementLeft,
        Disengaged = c.Disengaged, Dodging = c.Dodging, AttacksLeft = c.AttacksLeft, AttacksMade = c.AttacksMade, SneakAttackTurn = c.SneakAttackTurn, SavageAttackerTurn = c.SavageAttackerTurn, GiantBoonTurn = c.GiantBoonTurn, LifedrinkerTurn = c.LifedrinkerTurn,
        GuidedUntilTurn = c.GuidedUntilTurn, SleepStage = c.SleepStage, SleepDc = c.SleepDc, PoisonSleep = c.PoisonSleep, HoldDc = c.HoldDc, HoldCondition = c.HoldCondition, HoldAbility = c.HoldAbility, HoldWorsens = c.HoldWorsens, TimedConditions = c.TimedConditions, LastingConditions = c.LastingConditions, ImmuneTo = c.ImmuneTo, RegenerationStopped = c.RegenerationStopped, Hindrances = c.Hindrances, Choking = c.Choking, ChokingExhaustion = c.ChokingExhaustion, Shrink = c.Shrink, SplitFrom = c.SplitFrom, BecameMonster = c.BecameMonster, LimbDamage = c.LimbDamage, SeveredLimbs = c.SeveredLimbs, Possessing = c.Possessing, PossessedBy = c.PossessedBy, Form = c.Form, SteadyAimTurn = c.SteadyAimTurn, SkipTurn = c.SkipTurn, CharmedBy = c.CharmedBy, CharmBreak = c.CharmBreak, Dominated = c.Dominated, TurnedUntilRound = c.TurnedUntilRound, SpellConditions = c.SpellConditions, SpellsCast = c.SpellsCast, Concentration = c.Concentration, BlessedBy = c.BlessedBy, SanctuaryDc = c.SanctuaryDc, ItemInvisible = c.ItemInvisible, PlayedPipes = c.PlayedPipes, DisplacementSuppressed = c.DisplacementSuppressed, ThreatenedBy = c.ThreatenedBy.Count == 0 ? null : c.ThreatenedBy,
        ShieldActive = c.ShieldActive, SlotSpentTurn = c.SlotSpentTurn, ResistanceTurn = c.ResistanceTurn,
        GuardiansTurn = c.GuardiansTurn, ConfusedDc = c.ConfusedDc, DeadRounds = c.DeadRounds, HoldDamage = c.HoldDamage, HoldDamageType = c.HoldDamageType, HoldSpell = c.HoldSpell, HasteActionUsed = c.HasteActionUsed, Lethargic = c.Lethargic, LethargyActive = c.LethargyActive,
        FreeRetreatTurn = c.FreeRetreatTurn, CunningStrike = c.CunningStrike, CunningStrike2 = c.CunningStrike2, SteadyAimSpeedZero = c.SteadyAimSpeedZero,
        Raging = c.Raging, RageKeptTurn = c.RageKeptTurn, Reckless = c.Reckless, FrenzyTurn = c.FrenzyTurn, BrutalStrike = c.BrutalStrike, BrutalStrike2 = c.BrutalStrike2, BrutalStrikeTurn = c.BrutalStrikeTurn, TacticalMaster = c.TacticalMaster, HamstrungBy = c.HamstrungBy,
        QuiveringPalmPending = c.QuiveringPalmPending, QuiveringPalmTargetId = c.QuiveringPalmTargetId, MonkSuperiorDefenseUntilRound = c.MonkSuperiorDefenseUntilRound,
        PendingSmite = c.PendingSmite, PendingSmiteSlot = c.PendingSmiteSlot, SearingDice = c.SearingDice, SearingDc = c.SearingDc, Shining = c.Shining, ReadiedHit = c.ReadiedHit, WoundDc = c.WoundDc, Withered = c.Withered, DelayedDamage = c.DelayedDamage.Count == 0 ? null : c.DelayedDamage, Burning = c.Burning, OiledUntilRound = c.OiledUntilRound, SacredWeapon = c.SacredWeapon,
        Marked = c.Marked, Hexed = c.Hexed, EnsnaredDice = c.EnsnaredDice, ColossusTurn = c.ColossusTurn, HordeTurn = c.HordeTurn,
        StunPending = c.StunPending, StunTurn = c.StunTurn, PendingHurl = c.PendingHurl, HurlTurn = c.HurlTurn, StunnedBy = c.StunnedBy, ConcentrationBy = c.ConcentrationBy, Staggered = c.Staggered,
        InnateSorcery = c.InnateSorcery, WildShapeForm = c.WildShapeForm, ExtendedConcentration = c.ExtendedConcentration, Fleeing = c.Fleeing,
        Fled = c.Fled, MoraleChecked = c.MoraleChecked, Routed = c.Routed,
        SurgeUsed = c.SurgeUsed, CleaveUsed = c.CleaveUsed, NickUsed = c.NickUsed, FreeInteractionUsed = c.FreeInteractionUsed, AttackManipulations = c.AttackManipulations, LightExtraAttackUsed = c.LightExtraAttackUsed, LightAttackItemId = c.LightAttackItemId,
        VexTargetId = c.VexTargetId, VexTurns = c.VexTurns, SappedBy = c.SappedBy, SlowedBy = c.SlowedBy,
        AbjuredUntilRound = c.AbjuredUntilRound, DefenseMarks = c.DefenseMarks, NaturesSanctuaryUntilRound = c.NaturesSanctuaryUntilRound, SmiteOfProtectionActive = c.SmiteOfProtectionActive,
        SuperiorPreyTurn = c.SuperiorPreyTurn, SuperiorDefenseTurn = c.SuperiorDefenseTurn, SuperiorDefenseType = c.SuperiorDefenseType, NaturesVeilUntilRound = c.NaturesVeilUntilRound,
        StudiedTargetId = c.StudiedTargetId, StudiedTurns = c.StudiedTurns, StaggeringBlowBy = c.StaggeringBlowBy, StaggeringBlowDisadvantage = c.StaggeringBlowDisadvantage,
        SunderingBlowBy = c.SunderingBlowBy, DazedPending = c.DazedPending, Dazed = c.Dazed,
        DragonWingsActive = c.DragonWingsActive, PeerlessAimTurn = c.PeerlessAimTurn, NightSpiritHiding = c.NightSpiritHiding,
        HolyNimbusActive = c.HolyNimbusActive, ArcaneApotheosisTurn = c.ArcaneApotheosisTurn,
        KnockedOut = c.KnockedOut, Surrendered = c.Surrendered, GrappledBy = c.GrappledBy, GrappleDc = c.GrappleDc, GrappleEscapeDisadvantage = c.GrappleEscapeDisadvantage, PunchAndGrabTurn = c.PunchAndGrabTurn,
        HelpedBy = c.HelpedBy, HideDc = c.HideDc, NonLethal = c.NonLethal, InfluenceTried = c.InfluenceTried,
        Readied = c.Readied, ReadiedOption = c.ReadiedOption, ReadiedTarget = c.ReadiedTarget, Studied = c.Studied,
        ReadiedSpell = c.ReadiedSpell, ReadiedSpellCost = c.ReadiedSpellCost, ReadiedSpellSlot = c.ReadiedSpellSlot, SwallowedBy = c.SwallowedBy, SwallowedRound = c.SwallowedRound, Noticed = c.Noticed,
    };

    internal Combatant ToCombatant(Definitions.MonsterDefinition? monster) => new(Id, Name, Side, monster)
    {
        Npc = Npc,
        LightItemId = LightItemId,
        SummonedBy = SummonedBy, SummonKey = SummonKey, SummonSpell = SummonSpell, SummonItem = SummonItem, Vanished = Vanished,
        Tactics = Tactics,
        Initiative = Initiative, InitiativeModifier = InitiativeModifier,
        HitPoints = HitPoints, MaxHitPoints = MaxHitPoints, TemporaryHitPoints = TemporaryHitPoints, ArmorClass = ArmorClass,
        Conditions = new ConditionState { Active = Conditions.ToHashSet(), ExhaustionLevel = ExhaustionLevel },
        MountId = MountId, MountActionUsed = MountActionUsed, Delegated = Delegated, Dead = Dead, Stable = Stable, DeathSaveSuccesses = DeathSaveSuccesses, DeathSaveFailures = DeathSaveFailures,
        ActionUsed = ActionUsed, BonusActionUsed = BonusActionUsed, ReactionUsed = ReactionUsed, MovementLeft = MovementLeft,
        Disengaged = Disengaged, Dodging = Dodging, AttacksLeft = AttacksLeft, AttacksMade = AttacksMade, SneakAttackTurn = SneakAttackTurn, SavageAttackerTurn = SavageAttackerTurn, GiantBoonTurn = GiantBoonTurn, LifedrinkerTurn = LifedrinkerTurn,
        GuidedUntilTurn = GuidedUntilTurn, SleepStage = SleepStage, SleepDc = SleepDc, PoisonSleep = PoisonSleep, HoldDc = HoldDc, HoldCondition = HoldCondition, HoldAbility = HoldAbility, HoldWorsens = HoldWorsens, TimedConditions = TimedConditions, LastingConditions = LastingConditions, ImmuneTo = ImmuneTo, RegenerationStopped = RegenerationStopped, Hindrances = Hindrances, Choking = Choking, ChokingExhaustion = ChokingExhaustion, Shrink = Shrink, SplitFrom = SplitFrom, BecameMonster = BecameMonster, LimbDamage = LimbDamage, SeveredLimbs = SeveredLimbs, Possessing = Possessing, PossessedBy = PossessedBy, Form = Form, SteadyAimTurn = SteadyAimTurn, SkipTurn = SkipTurn, CharmedBy = CharmedBy, CharmBreak = CharmBreak, Dominated = Dominated, TurnedUntilRound = TurnedUntilRound, SpellConditions = SpellConditions, SpellsCast = SpellsCast, Concentration = Concentration, BlessedBy = BlessedBy, SanctuaryDc = SanctuaryDc, ItemInvisible = ItemInvisible, PlayedPipes = PlayedPipes, DisplacementSuppressed = DisplacementSuppressed, ThreatenedBy = ThreatenedBy ?? [],
        ShieldActive = ShieldActive, SlotSpentTurn = SlotSpentTurn, ResistanceTurn = ResistanceTurn,
        GuardiansTurn = GuardiansTurn, ConfusedDc = ConfusedDc, DeadRounds = DeadRounds, HoldDamage = HoldDamage, HoldDamageType = HoldDamageType, HoldSpell = HoldSpell, HasteActionUsed = HasteActionUsed, Lethargic = Lethargic, LethargyActive = LethargyActive,
        FreeRetreatTurn = FreeRetreatTurn, CunningStrike = CunningStrike, CunningStrike2 = CunningStrike2, SteadyAimSpeedZero = SteadyAimSpeedZero,
        Raging = Raging, RageKeptTurn = RageKeptTurn, Reckless = Reckless, FrenzyTurn = FrenzyTurn, BrutalStrike = BrutalStrike, BrutalStrike2 = BrutalStrike2, BrutalStrikeTurn = BrutalStrikeTurn, TacticalMaster = TacticalMaster, HamstrungBy = HamstrungBy,
        QuiveringPalmPending = QuiveringPalmPending, QuiveringPalmTargetId = QuiveringPalmTargetId, MonkSuperiorDefenseUntilRound = MonkSuperiorDefenseUntilRound,
        PendingSmite = PendingSmite, PendingSmiteSlot = PendingSmiteSlot, SearingDice = SearingDice, SearingDc = SearingDc, Shining = Shining, ReadiedHit = ReadiedHit, WoundDc = WoundDc, Withered = Withered, DelayedDamage = DelayedDamage ?? [], Burning = Burning, OiledUntilRound = OiledUntilRound, SacredWeapon = SacredWeapon,
        Marked = Marked, Hexed = Hexed, EnsnaredDice = EnsnaredDice, ColossusTurn = ColossusTurn, HordeTurn = HordeTurn,
        StunPending = StunPending, StunTurn = StunTurn, PendingHurl = PendingHurl, HurlTurn = HurlTurn, StunnedBy = StunnedBy ?? (StunnedByPlayer ? Fight.HeroId : null), ConcentrationBy = ConcentrationBy, Staggered = Staggered,
        InnateSorcery = InnateSorcery, WildShapeForm = WildShapeForm, ExtendedConcentration = ExtendedConcentration, Fleeing = Fleeing,
        Fled = Fled, MoraleChecked = MoraleChecked, Routed = Routed,
        SurgeUsed = SurgeUsed, CleaveUsed = CleaveUsed, NickUsed = NickUsed, FreeInteractionUsed = FreeInteractionUsed, AttackManipulations = AttackManipulations, LightExtraAttackUsed = LightExtraAttackUsed, LightAttackItemId = LightAttackItemId,
        VexTargetId = VexTargetId, VexTurns = VexTurns, SappedBy = SappedBy, SlowedBy = SlowedBy,
        AbjuredUntilRound = AbjuredUntilRound, DefenseMarks = DefenseMarks, NaturesSanctuaryUntilRound = NaturesSanctuaryUntilRound, SmiteOfProtectionActive = SmiteOfProtectionActive,
        SuperiorPreyTurn = SuperiorPreyTurn, SuperiorDefenseTurn = SuperiorDefenseTurn, SuperiorDefenseType = SuperiorDefenseType, NaturesVeilUntilRound = NaturesVeilUntilRound,
        StudiedTargetId = StudiedTargetId, StudiedTurns = StudiedTurns, StaggeringBlowBy = StaggeringBlowBy, StaggeringBlowDisadvantage = StaggeringBlowDisadvantage,
        SunderingBlowBy = SunderingBlowBy, DazedPending = DazedPending, Dazed = Dazed,
        DragonWingsActive = DragonWingsActive, PeerlessAimTurn = PeerlessAimTurn, NightSpiritHiding = NightSpiritHiding,
        HolyNimbusActive = HolyNimbusActive, ArcaneApotheosisTurn = ArcaneApotheosisTurn,
        KnockedOut = KnockedOut, Surrendered = Surrendered, GrappledBy = GrappledBy, GrappleDc = GrappleDc, GrappleEscapeDisadvantage = GrappleEscapeDisadvantage, PunchAndGrabTurn = PunchAndGrabTurn,
        HelpedBy = HelpedBy, HideDc = HideDc, NonLethal = NonLethal, InfluenceTried = InfluenceTried,
        Readied = Readied, ReadiedOption = ReadiedOption, ReadiedTarget = ReadiedTarget, Studied = Studied,
        ReadiedSpell = ReadiedSpell, ReadiedSpellCost = ReadiedSpellCost, ReadiedSpellSlot = ReadiedSpellSlot, SwallowedBy = SwallowedBy, SwallowedRound = SwallowedRound, Noticed = Noticed,
    };
}
