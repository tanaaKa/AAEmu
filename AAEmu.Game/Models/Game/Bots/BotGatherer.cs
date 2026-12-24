using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.DoodadObj.Funcs;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a bot pick up what grows wild around it: trees, ore, herbs. A node is used the way a client does it,
/// by casting the node's own skill on it, so labor, vocation and loot follow the normal rules.
/// </summary>
public class BotGatherer(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How close a bot stands to a doodad it uses, in meters</summary>
    public const float UseDistance = 1.8f;

    /// <summary>A doodad counts as within reach at this distance, in meters</summary>
    public const float UseReach = 3f;

    /// <summary>What kinds of doodad use count as gathering. Names of the server's doodad func types.</summary>
    private static readonly HashSet<string> s_gatherFuncs = new(StringComparer.Ordinal)
    {
        "DoodadFuncCutdown",
        "DoodadFuncOreMine",
        "DoodadFuncRockMine",
        "DoodadFuncPlantCollect",
        "DoodadFuncFruitPick",
        "DoodadFuncHarvest",
        "DoodadFuncCropHarvest",
        "DoodadFuncCerealHarvest",
        "DoodadFuncFiberCollect",
        "DoodadFuncSeedCollect",
        "DoodadFuncSpiceCollect",
        "DoodadFuncSoilCollect",
        "DoodadFuncCrystalCollect",
        "DoodadFuncDairyCollect",
        "DoodadFuncDyeingredientCollect",
        "DoodadFuncMedicalingredientMine",
        "DoodadFuncMachinePartsCollect",
        "DoodadFuncTreeByProductsCollect"
    };

    private static readonly TimeSpan s_scanInterval = TimeSpan.FromSeconds(3);

    /// <summary>A node the bot could not reach or use in this time is given up on</summary>
    private static readonly TimeSpan s_nodeTimeout = TimeSpan.FromSeconds(45);

    /// <summary>A node that did not work out is left alone for this long</summary>
    private static readonly TimeSpan s_ignoreTime = TimeSpan.FromMinutes(5);

    private readonly Dictionary<uint, DateTime> _ignoredUntil = [];
    private Doodad _node;
    private uint _skillId;
    private bool _used;
    private DateTime _nodeSince;
    private DateTime _nextScan;
    private DateTime _nextGatherAt;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Number of nodes gathered by all bots since the server started, for the status line</summary>
    public static int Gathered => s_gathered;

    private static int s_gathered;
    private static int s_scans;
    private static int s_nodesSeen;
    private static int s_refused;

    /// <summary>Why no node gets gathered, in numbers: searches made, searches that found a node, and casts the server refused</summary>
    private static long s_doodadsSeen;
    private static long s_wildSeen;
    private static long s_gatherableSeen;

    public static string Diagnostics => $"{s_scans} searches, {s_nodesSeen} found a node, {s_refused} casts refused; " +
        $"objects looked at: {s_doodadsSeen}, of the world: {s_wildSeen}, to gather: {s_gatherableSeen}; " +
        $"{s_templatesSeen.Count} kinds of object, {s_gatherNoSkill} of them to gather but without a skill, most common uses: {TopFuncs()}; " +
        $"vocations of the use skills: {TopVocations()}";

    // What the objects around bots can be used for, each kind of object counted once: shows why nothing is gathered
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> s_templatesSeen = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> s_funcsSeen = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> s_vocationsSeen = new();
    private static int s_gatherNoSkill;

    private static string TopVocations()
    {
        var top = s_vocationsSeen.OrderByDescending(pair => pair.Value).Take(8)
            .Select(pair => $"{(ActabilityType)pair.Key} {pair.Value}").ToList();
        return top.Count == 0 ? "none" : string.Join(", ", top);
    }

    private static string TopFuncs()
    {
        var top = s_funcsSeen.OrderByDescending(pair => pair.Value).Take(8)
            .Select(pair => $"{pair.Key.Replace("DoodadFunc", "")} {pair.Value}").ToList();
        return top.Count == 0 ? "none" : string.Join(", ", top);
    }

    private static void Note(Doodad doodad)
    {
        if (!s_templatesSeen.TryAdd(doodad.TemplateId, true))
            return;

        var funcs = doodad.CurrentFuncs;
        if (funcs == null || funcs.Count == 0)
        {
            s_funcsSeen.AddOrUpdate("nothing", 1, (_, count) => count + 1);
            return;
        }

        var gatherWithoutSkill = false;
        foreach (var func in funcs)
        {
            var type = func.FuncType ?? "unknown";
            var skillId = UseSkillOf(func);
            s_funcsSeen.AddOrUpdate(skillId > 0 ? type + "+skill" : type, 1, (_, count) => count + 1);
            gatherWithoutSkill |= skillId == 0 && IsGatherFunc(type);
            if (skillId > 0)
                s_vocationsSeen.AddOrUpdate(SkillManager.Instance.GetSkillTemplate(skillId)?.ActabilityGroupId ?? -1, 1, (_, count) => count + 1);
        }

        if (gatherWithoutSkill)
            Interlocked.Increment(ref s_gatherNoSkill);
    }

    /// <summary>True while the bot is walking to a node or working on it</summary>
    public bool IsBusy => _node != null;

    /// <summary>
    /// True for the doodad func types that mean chopping, mining or picking
    /// </summary>
    public static bool IsGatherFunc(string funcType)
    {
        return funcType != null && s_gatherFuncs.Contains(funcType);
    }

    /// <summary>
    /// True for the vocations that take things from the wild, which are logging, gathering and mining
    /// </summary>
    public static bool IsGatherVocation(int actabilityGroupId)
    {
        return (ActabilityType)actabilityGroupId is ActabilityType.Logging or ActabilityType.Gathering or ActabilityType.Mining;
    }

    /// <summary>
    /// Whether a use of a doodad is gathering. It is when the use is named as chopping, mining or picking,
    /// or when the skill it takes belongs to a gathering vocation.
    /// </summary>
    public static bool IsGatherUse(string funcType, uint skillId, int skillVocation)
    {
        return skillId > 0 && (IsGatherFunc(funcType) || IsGatherVocation(skillVocation));
    }

    /// <summary>
    /// The skill a player casts to use a doodad this way. This game version keeps it on the use itself for most
    /// doodads, the row that lists the use then has no skill.
    /// </summary>
    public static uint UseSkillOf(DoodadFunc func)
    {
        if (func.SkillId > 0)
            return func.SkillId;

        return DoodadManager.Instance.GetFuncTemplate(func.FuncId, func.FuncType) switch
        {
            DoodadFuncFakeUse fake => fake.FakeSkillId,
            DoodadFuncUse use => use.SkillId,
            _ => 0
        };
    }

    /// <summary>
    /// Forgets the node the bot was after
    /// </summary>
    public void Reset()
    {
        _node = null;
        _used = false;
    }

    /// <summary>
    /// Advances the gathering by one tick
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="mayStart">False when the bot has something better to do than starting on a new node</param>
    /// <returns>True while the bot is busy with a node and should be left to it</returns>
    public bool Update(Character character, DateTime now, bool mayStart)
    {
        if (!Config.Gather)
        {
            _node = null;
            return false;
        }

        if (_node == null)
        {
            if (!mayStart || now < _nextGatherAt || now < _nextScan)
                return false;

            _nextScan = now + s_scanInterval;
            if (!FindNode(character, now))
                return false;
        }

        // The cast runs by itself, and the bot must not walk off while it does
        if (character.SkillTask != null)
            return true;

        if (_used)
        {
            // The cast is over, with or without a harvest
            Finish(now);
            return false;
        }

        var node = _node;
        if (node.ObjId == 0 || now - _nodeSince > s_nodeTimeout || FindGatherSkill(node) != _skillId)
        {
            // Someone else took it, or the bot could not get to it
            Abandon(node, now);
            return false;
        }

        var position = character.Transform.World.Position;
        var target = node.Transform.World.Position;
        if (MathUtil.CalculateDistance(position, target) > UseReach)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(BotSteering.ApproachPoint(position, target, UseDistance));
            return true;
        }

        bot.Mover.Stop();
        if (!EnsureLabor(character, _skillId))
        {
            Abandon(node, now);
            return false;
        }

        // A scroll that speeds the work up is read first
        if (bot.Brain.PointShopper.ReadScrollFor(character, _skillId, now))
            return true;

        var result = UseDoodad(character, node, _skillId);
        if (result != SkillResult.Success)
        {
            // The first few are worth a line in the log, after that the count in the bot list is enough
            if (Interlocked.Increment(ref s_refused) <= 10)
                Logger.Warn($"Bot {bot.Name} could not gather doodad {node.TemplateId} with skill {_skillId}: {result}");
            Abandon(node, now);
            return false;
        }

        _used = true;
        Interlocked.Increment(ref s_gathered);
        return true;
    }

    /// <summary>
    /// Casts a doodad's skill on it, the same call a client's use key ends up in
    /// </summary>
    public static SkillResult UseDoodad(Character character, Doodad doodad, uint skillId)
    {
        var template = SkillManager.Instance.GetSkillTemplate(skillId);
        if (template == null)
            return SkillResult.Failure;

        var skill = new Skill(template);
        var caster = new SkillCasterUnit(character.ObjId);
        var target = SkillCastTarget.GetByType(SkillCastTargetType.Doodad);
        target.ObjId = doodad.ObjId;
        return skill.Use(character, caster, target, SkillObject.GetByType(SkillObjectType.None), true, out _);
    }

    /// <summary>
    /// Makes sure the character has the labor a skill costs. Bots are given the labor they lack when the server is set up that way.
    /// </summary>
    /// <returns>False when the character cannot pay for the skill</returns>
    public static bool EnsureLabor(Character character, uint skillId)
    {
        var cost = SkillManager.Instance.GetSkillTemplate(skillId)?.ConsumeLaborPower ?? 0;
        if (cost <= 0 || character.LaborPower >= cost)
            return true;
        if (!Config.FreeLabor)
            return false;

        character.ChangeLabor((short)Math.Min(short.MaxValue - character.LaborPower, Math.Max(cost, 200)), 0);
        return character.LaborPower >= cost;
    }

    /// <summary>
    /// True for doodads that belong to the world, not to a player, a house or a vehicle
    /// </summary>
    public static bool IsWild(Doodad doodad)
    {
        return doodad.OwnerType == DoodadOwnerType.System && doodad.OwnerId == 0 && doodad.ParentObjId == 0
               && doodad.Despawn == DateTime.MinValue;
    }

    /// <summary>
    /// The skill that gathers from a doodad in the state it is in now
    /// </summary>
    /// <returns>0 when there is nothing to gather from it right now</returns>
    private static uint FindGatherSkill(Doodad doodad)
    {
        var funcs = doodad.CurrentFuncs;
        if (funcs == null)
            return 0;

        foreach (var func in funcs)
        {
            var skillId = UseSkillOf(func);
            if (skillId == 0)
                continue;
            if (IsGatherUse(func.FuncType, skillId, SkillManager.Instance.GetSkillTemplate(skillId)?.ActabilityGroupId ?? 0))
                return skillId;
        }

        return 0;
    }

    private bool FindNode(Character character, DateTime now)
    {
        foreach (var expired in _ignoredUntil.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
            _ignoredUntil.Remove(expired);

        Doodad best = null;
        uint bestSkill = 0;
        var bestDistance = Config.GatherRadius;

        foreach (var doodad in WorldManager.GetAround<Doodad>(character, Config.GatherRadius))
        {
            if (doodad == null)
                continue;
            Interlocked.Increment(ref s_doodadsSeen);
            if (!IsWild(doodad))
                continue;
            Interlocked.Increment(ref s_wildSeen);
            Note(doodad);
            if (_ignoredUntil.ContainsKey(doodad.ObjId))
                continue;

            var skillId = FindGatherSkill(doodad);
            if (skillId == 0)
                continue;
            Interlocked.Increment(ref s_gatherableSeen);

            var distance = character.GetDistanceTo(doodad);
            if (distance >= bestDistance)
                continue;

            best = doodad;
            bestSkill = skillId;
            bestDistance = distance;
        }

        Interlocked.Increment(ref s_scans);
        if (best == null)
            return false;

        // The server casts a gathering skill even at zero labor, so the reserve is kept here
        var laborCost = SkillManager.Instance.GetSkillTemplate(bestSkill)?.ConsumeLaborPower ?? 0;
        if (!BotFarmerRules.CanAffordLabor(character.LaborPower, laborCost, Config.LaborReserve, Config.FreeLabor) || !EnsureLabor(character, bestSkill))
            return false;

        Interlocked.Increment(ref s_nodesSeen);

        _node = best;
        _skillId = bestSkill;
        _used = false;
        _nodeSince = now;
        return true;
    }

    private void Finish(DateTime now)
    {
        _node = null;
        _used = false;

        // A player does not strip a field bare without looking up, and the bot has hunting to do in between
        var pause = Config.GatherPauseSeconds;
        _nextGatherAt = now + TimeSpan.FromSeconds(pause + Random.Shared.NextDouble() * pause);
    }

    private void Abandon(Doodad node, DateTime now)
    {
        if (node.ObjId != 0)
            _ignoredUntil[node.ObjId] = now + s_ignoreTime;
        _node = null;
        _used = false;
    }
}
