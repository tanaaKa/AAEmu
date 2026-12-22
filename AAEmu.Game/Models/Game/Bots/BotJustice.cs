using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Crime;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What the justice system has a bot doing</summary>
public enum BotJusticeRole
{
    None,

    /// <summary>Arrested and waiting in the cell next to the court</summary>
    Arrested,

    /// <summary>In the dock while its trial runs</summary>
    OnTrial,

    /// <summary>On a jury seat</summary>
    Juror,

    /// <summary>Sitting out its sentence</summary>
    Jailed
}

/// <summary>
/// The choices a bot makes about crime and trials, kept apart from the game so they can be tested
/// </summary>
public static class BotJusticeRules
{
    /// <summary>
    /// Whether a bot is one of those that steal crops
    /// </summary>
    public static bool IsThief(string botName, int percent)
    {
        return BotGrowthRules.Lot(botName, 6) < percent;
    }

    /// <summary>
    /// Whether a bot is one of those that can be called for jury duty
    /// </summary>
    public static bool IsJuror(bool enabled, string botName, int percent, int level, int minLevel)
    {
        return enabled && level >= minLevel && BotGrowthRules.Lot(botName, 7) < percent;
    }

    /// <summary>
    /// Whether a thief takes a plant that is not its own
    /// </summary>
    /// <param name="ownerIsBot">Null when the owner is not online, so nobody can tell</param>
    public static bool MaySteal(bool thief, bool ownedByCharacter, uint ownerId, uint characterId, bool? ownerIsBot, bool robPlayers)
    {
        if (!thief || !ownedByCharacter || ownerId == 0 || ownerId == characterId)
            return false;

        return robPlayers || ownerIsBot == true;
    }

    /// <summary>
    /// What a juror votes for. The more crimes on record, the harder the sentence.
    /// </summary>
    /// <param name="crimes">How many reported crimes the trial is about</param>
    /// <param name="mercyRoll">0 to 99</param>
    /// <param name="moodRoll">Any number, makes jurors differ by one step</param>
    public static TrialSentenceResult Verdict(int crimes, int mercyRoll, int mercyPercent, int moodRoll)
    {
        if (mercyRoll < mercyPercent)
            return TrialSentenceResult.NotGuilty;

        var severity = 1 + Math.Max(0, crimes) / 3 + (Math.Abs(moodRoll) % 3 - 1);
        return (TrialSentenceResult)Math.Clamp(severity + 1, (int)TrialSentenceResult.Guilty1, (int)TrialSentenceResult.Guilty5);
    }

    /// <summary>
    /// Whether one more bot may take a seat on a jury
    /// </summary>
    public static bool MayJoinJury(int botsOnJury, int maxBots, int freeSeats)
    {
        return freeSeats > 0 && botsOnJury < maxBots;
    }
}

/// <summary>
/// Takes a bot through the justice system the way a client would: an arrested bot pleads guilty or asks for a
/// trial, stands in the dock and sits out its sentence. Other bots take a jury seat and vote, and report the
/// footprints and bloodstains they walk past. The game only tells clients where to go, so the bot moves itself.
/// </summary>
public class BotJustice(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private const float PlaceRadius = 25f;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_idleInterval = TimeSpan.FromSeconds(30);
    private static int s_arrests;
    private static int s_trialsAsked;
    private static int s_pleas;
    private static int s_juryDuties;
    private static int s_verdicts;
    private static int s_reports;
    private static int s_jailed;

    private DateTime _nextCheck;
    private DateTime _nextIdleCheck;
    private DateTime _actAt;
    private JVector? _before;
    private uint _trialId;
    private TrialStep _actedAtStep = TrialStep.Invalid;
    private bool _replied;
    private readonly HashSet<uint> _seenEvidence = [];

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_arrests} bots arrested ({s_trialsAsked} asked for a trial, {s_pleas} pleaded guilty), {s_jailed} jailed, "
        + $"{s_juryDuties} jury seats taken, {s_verdicts} verdicts given, {s_reports} crimes reported";

    public BotJusticeRole Role { get; private set; }

    /// <summary>While this is true the bot does nothing else</summary>
    public bool IsBusy => Role != BotJusticeRole.None;

    public string Status => Role switch
    {
        BotJusticeRole.Arrested => "arrested",
        BotJusticeRole.OnTrial => "on trial",
        BotJusticeRole.Juror => "on a jury",
        BotJusticeRole.Jailed => "in jail",
        _ => ""
    };

    public void Reset()
    {
        Role = BotJusticeRole.None;
        _before = null;
        _trialId = 0;
        _replied = false;
        _actedAtStep = TrialStep.Invalid;
        _seenEvidence.Clear();
    }

    /// <summary>
    /// Called on every decision tick, before anything else the bot does
    /// </summary>
    /// <returns>True while the justice system has the bot</returns>
    public bool Update(Character character, DateTime now)
    {
        if (!Config.Justice)
            return false;
        if (now < _nextCheck)
            return IsBusy;
        _nextCheck = now + s_checkInterval;

        try
        {
            var trials = TrialManager.Instance.GetTrials();
            var own = trials.FirstOrDefault(trial => trial.DefendantId == character.Id && trial.Step < TrialStep.Cleanup);
            if (own != null)
                return UpdateDefendant(character, own, now);

            if (character.Buffs.CheckBuffTag((uint)BuffConstants.TagPrisoner))
                return UpdateJail(character);

            var seat = trials.SelectMany(trial => trial.Jury.Values.Select(box => (Trial: trial, Box: box)))
                .FirstOrDefault(entry => entry.Box.JuryMember == character && entry.Trial.Step < TrialStep.Cleanup);
            if (seat.Trial != null)
                return UpdateJuror(character, seat.Trial, seat.Box, now);

            if (IsBusy)
                Release(character);

            if (now >= _nextIdleCheck && !character.IsInBattle && !character.IsDead)
            {
                _nextIdleCheck = now + s_idleInterval;
                KeepJuryPoints(character);
                if (!TakeJurySeat(character, trials))
                    ReportEvidence(character);
            }

            return IsBusy;
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble with the justice system");
            return IsBusy;
        }
    }

    private bool UpdateDefendant(Character character, TrialData trial, DateTime now)
    {
        if (_trialId != trial.Id)
        {
            // Just arrested, where the bot was is where it goes back to
            _before ??= character.Transform.World.Position;
            _trialId = trial.Id;
            _replied = false;
            _actedAtStep = TrialStep.Invalid;
            _actAt = now + TimeSpan.FromSeconds(Random.Shared.Next(6, 25));
            Interlocked.Increment(ref s_arrests);
            Logger.Info($"Bot {bot.Name} was arrested with {character.CrimePoint} crime points");
        }

        if (trial.Step == TrialStep.DefendantAwaitingTrial)
        {
            Role = BotJusticeRole.Arrested;
            StandAt(character, trial.CourtRoom?.Jail?.X, trial.CourtRoom?.Jail?.Y, trial.CourtRoom?.Jail?.Z);
            if (!_replied && now >= _actAt)
            {
                _replied = true;
                var wantsTrial = Random.Shared.Next(100) < Config.TrialPercent;
                Interlocked.Increment(ref wantsTrial ? ref s_trialsAsked : ref s_pleas);

                // Field order of CSReplyImprisonOrTrialPacket
                bot.Send<CSReplyImprisonOrTrialPacket>(stream => stream.Write(wantsTrial));
            }

            return true;
        }

        Role = BotJusticeRole.OnTrial;
        StandAt(character, trial.CourtRoom?.Defendant?.X, trial.CourtRoom?.Defendant?.Y, trial.CourtRoom?.Defendant?.Z);
        if (trial.Step == TrialStep.ClosingStatement && _actedAtStep != trial.Step)
        {
            // A bot has nothing to say for itself
            _actedAtStep = trial.Step;
            var trialId = trial.Id;
            bot.Send<CSSkipFinalStatementPacket>(stream => stream.Write(trialId));
        }

        return true;
    }

    private bool UpdateJail(Character character)
    {
        if (Role != BotJusticeRole.Jailed)
        {
            _before ??= character.Transform.World.Position;
            Role = BotJusticeRole.Jailed;
            Interlocked.Increment(ref s_jailed);
        }

        var motherFaction = character.Faction?.MotherId ?? default;
        var jail = AppConfiguration.Instance.Justice.Jails.FirstOrDefault(entry => entry.Faction == motherFaction)
                   ?? AppConfiguration.Instance.Justice.Jails.FirstOrDefault();
        StandAt(character, jail?.Pos?.X, jail?.Pos?.Y, jail?.Pos?.Z);
        return true;
    }

    private bool UpdateJuror(Character character, TrialData trial, TrialJuryBox box, DateTime now)
    {
        if (Role != BotJusticeRole.Juror || _trialId != trial.Id)
        {
            _before ??= character.MainWorldPosition?.World.Position ?? character.Transform.World.Position;
            Role = BotJusticeRole.Juror;
            _trialId = trial.Id;
            _actedAtStep = TrialStep.Invalid;
            _actAt = default;
        }

        var seat = box.Seat?.Transform.World.Position;
        StandAt(character, seat?.X, seat?.Y, seat?.Z);

        if (trial.Step is not (TrialStep.ConfirmCriminalRecord or TrialStep.JuryVerdict) || _actedAtStep == trial.Step)
            return true;

        if (_actAt == default)
        {
            // Reading the record and making up its mind takes a juror a moment
            _actAt = now + TimeSpan.FromSeconds(Random.Shared.Next(8, 30));
            return true;
        }

        if (now < _actAt)
            return true;

        _actAt = default;
        _actedAtStep = trial.Step;
        var trialId = trial.Id;
        var seatId = box.SeatId;
        if (trial.Step == TrialStep.ConfirmCriminalRecord)
        {
            // Field order of CSJuryEndTestimonyPacket
            bot.Send<CSJuryEndTestimonyPacket>(stream =>
            {
                stream.Write(trialId);
                stream.Write(seatId);
            });
            return true;
        }

        var sentence = (byte)BotJusticeRules.Verdict(trial.EvidenceList?.Count ?? 0, Random.Shared.Next(100),
            Config.JuryMercyPercent, Random.Shared.Next());

        // Field order of CSJuryVerdictPacket
        bot.Send<CSJuryVerdictPacket>(stream =>
        {
            stream.Write(trialId);
            stream.Write(seatId);
            stream.Write(sentence);
        });
        Interlocked.Increment(ref s_verdicts);
        return true;
    }

    /// <summary>
    /// The trial or the sentence is over: back to where the bot was
    /// </summary>
    private void Release(Character character)
    {
        var role = Role;
        Role = BotJusticeRole.None;
        _trialId = 0;
        _replied = false;
        _actedAtStep = TrialStep.Invalid;

        var back = _before;
        _before = null;
        character.MainWorldPosition = null;
        character.DisabledSetPosition = false;
        if (back.HasValue)
            BotManager.Instance.Teleport(bot, back.Value.X, back.Value.Y, back.Value.Z);

        Logger.Info($"Bot {bot.Name} is free again after being {role}");
    }

    /// <summary>
    /// Puts the bot where the game told its client to go, and keeps it there
    /// </summary>
    private void StandAt(Character character, float? x, float? y, float? z)
    {
        bot.Mover.Stop();
        if (!x.HasValue || !y.HasValue || !z.HasValue)
            return;

        var place = new JVector(x.Value, y.Value, z.Value);
        if (MathUtil.CalculateDistance(character.Transform.World.Position, place) <= PlaceRadius)
            return;

        // The game waits for a client to say the teleport ended, which a bot never does
        character.DisabledSetPosition = false;
        BotManager.Instance.Teleport(bot, place.X, place.Y, place.Z);
    }

    /// <summary>
    /// The game only calls characters with jury points for jury duty, and bots do not do the quest that gives them
    /// </summary>
    private void KeepJuryPoints(Character character)
    {
        if (character.JuryPoint <= 0 && BotJusticeRules.IsJuror(true, bot.Name, Config.JurorPercent, character.Level, Config.JurorMinLevel))
            character.JuryPoint = 1;
    }

    /// <returns>True when the bot answered a call for jurors</returns>
    private bool TakeJurySeat(Character character, List<TrialData> trials)
    {
        if (character.JuryPoint <= 0 || bot.Social.Leader != null || character.IsInDuel
            || character.CrimePoint >= CrimeManager.WantedCrimePointThreshold
            || !BotJusticeRules.IsJuror(true, bot.Name, Config.JurorPercent, character.Level, Config.JurorMinLevel))
            return false;

        var motherFaction = character.Faction?.MotherId ?? default;
        foreach (var trial in trials)
        {
            if (trial.Step != TrialStep.AwaitingJurySummons || trial.CourtRoom?.Faction != motherFaction || trial.DefendantId == character.Id)
                continue;

            var free = trial.Jury.Values.Count(box => box.JuryMember == null);
            var bots = trial.Jury.Values.Count(box => box.JuryMember != null && BotManager.IsBot(box.JuryMember));
            if (!BotJusticeRules.MayJoinJury(bots, Config.JuryMaxBots, free))
                continue;

            var trialId = trial.Id;
            // Field order of CSReplyInviteJuryPacket
            bot.Send<CSReplyInviteJuryPacket>(stream =>
            {
                stream.Write(true);
                stream.Write(trialId);
            });

            if (trial.Jury.Values.All(box => box.JuryMember != character))
                return false;

            Interlocked.Increment(ref s_juryDuties);
            _nextCheck = default;
            return true;
        }

        return false;
    }

    private void ReportEvidence(Character character)
    {
        if (!Config.ReportCrimes || Config.ReportCrimePercent <= 0)
            return;

        foreach (var doodad in WorldManager.GetAround<Doodad>(character, Config.ReportCrimeRadius))
        {
            if (doodad.OwnerType != DoodadOwnerType.Character || doodad.OwnerId == 0 || doodad.OwnerId == character.Id)
                continue;
            if (doodad.CurrentFuncs == null || !doodad.CurrentFuncs.Any(func => func.FuncType == "DoodadFuncEvidenceItemLoot"))
                continue;

            // One look at each piece of evidence, whether the bot reports it or walks on
            if (!_seenEvidence.Add(doodad.ObjId))
                continue;
            if (_seenEvidence.Count > 200)
                _seenEvidence.Clear();
            if (Random.Shared.Next(100) >= Config.ReportCrimePercent)
                continue;

            var objId = doodad.ObjId;
            // Field order of CSReportCrimePacket
            bot.Send<CSReportCrimePacket>(stream =>
            {
                stream.WriteBc(objId);
                stream.Write(0u);
                stream.Write(0);
                stream.Write(0u);
                stream.Write("");
            });
            Interlocked.Increment(ref s_reports);
            return;
        }
    }
}
