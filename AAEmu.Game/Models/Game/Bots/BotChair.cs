using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.DoodadObj.Funcs;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Skills.Static;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What sitting down on something takes</summary>
/// <param name="SkillId">The skill that sits a character down</param>
/// <param name="Kind">Whether it is a chair, a bench or a bed</param>
public readonly record struct BotSeat(uint SkillId, BondKind Kind);

/// <summary>
/// Has a bot sit down on a chair or a bench nearby while it hangs around in town, and get up again.
/// A bench on a carriage works the same way, see <see cref="BotPassenger"/>.
/// </summary>
public class BotChair(Bot bot)
{
    /// <summary>How far from the middle of a chair the bot walks, in meters</summary>
    private const float StandOffDistance = 1.2f;

    /// <summary>The farthest a character can sit down from, in meters</summary>
    private const float Reach = 3f;

    /// <summary>A chair this much higher or lower stands on another floor, in meters</summary>
    private const float SameFloor = 1.5f;

    private static readonly TimeSpan s_walkTime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_sitDownTime = TimeSpan.FromSeconds(3);

    private static int s_sat;

    private Doodad _chair;
    private DateTime _limit;
    private bool _used;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>How often bots sat down in town, for /bot info</summary>
    public static int Sat => s_sat;

    /// <summary>True from the moment the bot has picked a chair until it gets up again</summary>
    public bool IsBusy => _chair != null;

    public bool IsSitting => _chair is { } chair && bot.Character?.Bonding is { } seat && seat.ObjId == chair.ObjId;

    /// <summary>
    /// Whether a bot may sit down there. Beds are for sleeping, and the seats of a court room are for its jurors.
    /// </summary>
    public static bool IsForAnyone(uint templateId, BondKind kind)
    {
        return kind is >= BondKind.BondChairSingle and <= BondKind.BondChairQuadra && templateId is < FirstJurySeat or > LastJurySeat;
    }

    // See TrialCourtRoom
    private const uint FirstJurySeat = 4937;
    private const uint LastJurySeat = 4956;

    /// <summary>
    /// What sitting down on a doodad takes
    /// </summary>
    /// <returns>Null for a doodad nobody can sit on</returns>
    public static BotSeat? SeatOf(Doodad doodad)
    {
        foreach (var func in DoodadManager.Instance.GetFuncsForGroup(doodad.FuncGroupId))
        {
            if (func.SkillId > 0 && func.FuncType == nameof(DoodadFuncAttachment)
                && DoodadManager.Instance.GetFuncTemplate(func.FuncId, func.FuncType) is DoodadFuncAttachment attachment)
                return new BotSeat(func.SkillId, attachment.BondKindId);
        }

        return null;
    }

    /// <summary>
    /// Gets up from whatever the bot sits on, the way a client asks for it
    /// </summary>
    public static void Leave(Bot bot, Character character)
    {
        if (character.Bonding is not { } seat)
            return;

        var (sitter, bench) = (character.ObjId, seat.ObjId);
        bot.Send<CSUnbondDoodadPacket>(stream =>
        {
            stream.WriteBc(sitter);
            stream.WriteBc(bench);
        });
        bot.Mover.ClearPath();
    }

    /// <summary>
    /// Looks for a free chair and walks up to it
    /// </summary>
    /// <returns>False when there is none nearby</returns>
    public bool Look(Character character, DateTime now)
    {
        var position = character.Transform.World.Position;
        var chairs = WorldManager.GetAround<Doodad>(character, Config.TownSitRadius)
            .Where(doodad => MathF.Abs(doodad.Transform.World.Position.Z - position.Z) < SameFloor && BotGatherer.IsWild(doodad)
                             && SeatOf(doodad) is { } seat && IsForAnyone(doodad.TemplateId, seat.Kind)
                             && doodad.Seat.HasFreeSeat(doodad.ObjId))
            .ToList();
        if (chairs.Count == 0)
            return false;

        _chair = chairs[Random.Shared.Next(chairs.Count)];
        _limit = now + s_walkTime;
        _used = false;
        bot.Mover.Goto(BotTravelRules.StandOff(position, _chair.Transform.World.Position, StandOffDistance));
        return true;
    }

    /// <summary>
    /// Has the bot sit down once it stands in front of its chair
    /// </summary>
    /// <returns>True at the moment the bot sits</returns>
    public bool Update(Character character, DateTime now)
    {
        if (IsSitting)
        {
            // Told only once
            if (!_used)
                return false;

            _used = false;
            Interlocked.Increment(ref s_sat);
            return true;
        }

        var distance = BotTravelRules.Distance(character.Transform.World.Position, _chair.Transform.World.Position);
        if (now > _limit || (bot.Mover.IsIdle && distance > Reach))
        {
            bot.Mover.Stop();
            _chair = null;
            return false;
        }

        if (_used || !bot.Mover.IsIdle)
            return false;

        if (character.IsRiding)
            bot.Brain.DismountLostMount(character);
        if (!_chair.Seat.HasFreeSeat(_chair.ObjId) || SeatOf(_chair) is not { } seat
            || BotGatherer.UseDoodad(character, _chair, seat.SkillId) != SkillResult.Success)
        {
            _chair = null;
            return false;
        }

        _used = true;
        _limit = now + s_sitDownTime;
        return false;
    }

    public void GetUp(Character character)
    {
        if (_chair == null)
            return;

        if (character != null && IsSitting)
            Leave(bot, character);
        _chair = null;
    }
}
