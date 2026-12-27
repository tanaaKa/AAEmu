using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Quests.Static;
using AAEmu.Game.Models.Game.Quests.Templates;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a bot do quests the way a player does: walk to an NPC that has one, take it, do what it asks,
/// and walk to where it is handed in. Every step goes through the packet a client would send.
/// The fighting itself stays with <see cref="BotBrain"/>, this class only says what to hunt and where.
/// </summary>
public class BotQuester(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How close a bot stands to an NPC it talks to, in meters</summary>
    private const float TalkDistance = 2.5f;

    /// <summary>An NPC counts as within talking reach at this distance, in meters</summary>
    private const float TalkReach = 4f;

    /// <summary>How far around itself a bot looks for the NPC or doodad it came for, in meters</summary>
    private const float LookRadius = 60f;

    /// <summary>A bot this close to where an NPC should be and not seeing it concludes it is not there, in meters</summary>
    private const float ArrivedRange = 8f;

    private static readonly TimeSpan s_thinkInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_giverSearchInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_moveOnSearchInterval = TimeSpan.FromSeconds(90);

    /// <summary>A quest that did not work out is not tried again for this long</summary>
    private static readonly TimeSpan s_skipTime = TimeSpan.FromHours(2);

    /// <summary>A quest doodad that was just used is left alone for this long, it needs a moment to change</summary>
    private static readonly TimeSpan s_doodadCooldown = TimeSpan.FromSeconds(20);

    /// <summary>A place where nothing was left to pick up is not visited again for this long</summary>
    private static readonly TimeSpan s_emptyPlaceTime = TimeSpan.FromMinutes(3);

    /// <summary>So many places in a row without anything to use, and the bot gives the quest up</summary>
    private const int MaxEmptyPlaces = 20;

    private static readonly HashSet<uint> s_noPrey = [];

    private readonly Dictionary<uint, DateTime> _skippedUntil = [];
    private readonly Dictionary<uint, DateTime> _usedDoodads = [];
    private readonly Dictionary<JVector, DateTime> _emptyPlaces = [];
    private int _emptyPlacesInARow;
    private HashSet<uint> _prey = s_noPrey;
    private uint _questId;
    private long _progressMark = -1;
    private DateTime _progressAt;
    private int _uses;
    private int _refusedUses;
    private DateTime _nextThink;
    private DateTime _nextGiverSearch;
    private DateTime _nextMoveOnSearch;
    private uint _offerQuestId;
    private uint _offerNpcId;
    private JVector _offerPosition;
    private JVector? _walkGoal;
    private bool _busy;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>A delivery to the next village is as far as a bot goes for a new quest</summary>
    private static float VisitRadius => Math.Max(Config.QuestTravelRadius, Config.QuestMoveOnRadius);

    /// <summary>Quests this bot handed in since the server started</summary>
    public int OwnCompleted { get; private set; }

    /// <summary>The quest the bot is working on, 0 for none</summary>
    public uint CurrentQuestId => _questId;

    /// <summary>Quests handed in by all bots since the server started, for the status line</summary>
    public static int Completed => s_completed;

    /// <summary>Quests taken by all bots since the server started, for the status line</summary>
    public static int Accepted => s_accepted;

    /// <summary>Quests the bots gave up on since the server started, for the status line</summary>
    public static int Abandoned => s_abandoned;

    private static int s_completed;
    private static int s_movedOn;

    /// <summary>How often a bot left for another area because it ran out of quests, for the status line</summary>
    public static int MovedOn => s_movedOn;
    private static int s_accepted;
    private static int s_abandoned;

    /// <summary>What the bot is doing for its quest, in words, for the bot list</summary>
    public string Status { get; private set; } = "";

    /// <summary>
    /// Where the NPCs of the current quest are. The brain hunts around this point instead of where the bot started.
    /// </summary>
    public JVector? HuntGround { get; private set; }

    /// <summary>
    /// True when killing this NPC counts for the current quest
    /// </summary>
    public bool IsPrey(Npc npc)
    {
        return _prey.Contains(npc.TemplateId);
    }

    /// <summary>
    /// True when the current quest asks for kills
    /// </summary>
    public bool HasPrey => _prey.Count > 0;

    /// <summary>
    /// Forgets everything, for when the bot leaves the world or stops acting on its own.
    /// The quests themselves stay in the character's journal and are picked up again later.
    /// </summary>
    public void Reset()
    {
        _prey = s_noPrey;
        _questId = 0;
        _progressMark = -1;
        _offerQuestId = 0;
        _walkGoal = null;
        _busy = false;
        HuntGround = null;
        Status = "";
    }

    /// <summary>
    /// Advances the questing by one tick
    /// </summary>
    /// <returns>True while the bot is on its way somewhere for a quest and should not wander off</returns>
    public bool Update(Character character, DateTime now)
    {
        if (!Config.Quest || character.Transform.InstanceId != WorldManager.DefaultInstanceId)
        {
            if (_questId != 0 || _busy)
                Reset();
            return false;
        }

        if (now < _nextThink)
            return _busy;

        _nextThink = now + s_thinkInterval;
        try
        {
            _busy = Think(character, now);
        }
        catch (Exception e)
        {
            // Quest data is full of special cases. One odd quest must not stop the bot, or the other bots.
            Logger.Warn(e, $"Bot {bot.Name} failed on quest {_questId}, the quest is skipped");
            if (_questId != 0)
                Abandon(character, _questId, now, "error");
            _busy = false;
        }

        return _busy;
    }

    private bool Think(Character character, DateTime now)
    {
        var quest = CurrentQuest(character, now);
        if (quest == null)
        {
            _prey = s_noPrey;
            HuntGround = null;
            return SeekQuest(character, now);
        }

        var template = QuestManager.Instance.GetTemplate(quest.TemplateId);
        if (template == null)
            return false;

        // A quest that does not move for a long time is one the bot cannot do after all
        var mark = ProgressMark(quest);
        if (quest.TemplateId != _questId || mark != _progressMark)
        {
            _questId = quest.TemplateId;
            _progressMark = mark;
            _progressAt = now;
            _uses = 0;
            _refusedUses = 0;
            _emptyPlacesInARow = 0;
        }
        else if (now - _progressAt > TimeSpan.FromMinutes(Config.QuestStallMinutes))
        {
            Abandon(character, quest.TemplateId, now, "no progress");
            return false;
        }

        var task = NextTask(character, quest, template);
        if (task.Kind != BotQuestTaskKind.Hunt)
        {
            _prey = s_noPrey;
            HuntGround = null;
        }

        switch (task.Kind)
        {
            case BotQuestTaskKind.Hunt:
                return Hunt(character, quest, task);
            case BotQuestTaskKind.Talk:
            case BotQuestTaskKind.ReportNpc:
                return VisitNpc(character, quest, template, task, now);
            case BotQuestTaskKind.UseDoodad:
            case BotQuestTaskKind.ReportDoodad:
                return VisitDoodad(character, quest, template, task, now);
            case BotQuestTaskKind.ReportJournal:
                Status = $"quest {quest.TemplateId}: handing in";
                Report(quest, template, 0, 0);
                return false;
            default:
                Status = $"quest {quest.TemplateId}: waiting";
                return false;
        }
    }

    /// <summary>
    /// The quest the bot works on: the one it was on, otherwise any quest in its journal that bots can do
    /// </summary>
    private Quest CurrentQuest(Character character, DateTime now)
    {
        var active = character.Quests.ActiveQuests;
        if (_questId != 0 && active.TryGetValue(_questId, out var current))
            return current;

        if (_questId != 0)
        {
            // Gone from the journal without the bot dropping it: handed in, or failed by the server
            if (character.Quests.HasQuestCompleted(_questId))
            {
                Interlocked.Increment(ref s_completed);
                OwnCompleted++;
                Logger.Info($"Bot {bot.Name} completed quest {_questId}");
            }

            _questId = 0;
            _walkGoal = null;
            _nextGiverSearch = now;
        }

        foreach (var quest in active.Values.ToList())
        {
            if (IsSkipped(quest.TemplateId, now) || !BotQuestCatalog.IsSupported(character.ParentWorld, quest.TemplateId))
                continue;

            return quest;
        }

        return null;
    }

    private static long ProgressMark(Quest quest)
    {
        long mark = (int)quest.Step * 1_000_000L + (int)quest.Status * 100_000L;
        foreach (var count in quest.GetObjectives(quest.Step))
            mark += count;
        return mark;
    }

    private static BotQuestTask NextTask(Character character, Quest quest, QuestTemplate template)
    {
        if (quest.Step >= QuestComponentKind.Ready || quest.GetQuestObjectiveStatus() >= QuestObjectiveStatus.QuestComplete)
            return BotQuestRules.ReportTask(template, component => IsActive(component, character));

        foreach (var component in template.GetComponents(QuestComponentKind.Progress))
        {
            if (!IsActive(component, character))
                continue;

            foreach (var act in component.ActTemplates)
            {
                if (!act.CountsAsAnObjective || act.ThisComponentObjectiveIndex == 0xFF)
                    continue;
                if (act.GetObjective(quest) >= BotQuestRules.ObjectiveGoal(template, act))
                    continue;

                var task = BotQuestRules.ObjectiveTask(template, act);
                if (task.Kind != BotQuestTaskKind.Wait)
                    return task;
            }
        }

        return new BotQuestTask(BotQuestTaskKind.Wait);
    }

    private static bool IsActive(QuestComponentTemplate component, Character character)
    {
        return UnitRequirementsGameData.Instance.CanComponentRun(component, character);
    }

    #region Taking a quest

    /// <summary>
    /// Finds an NPC with a quest for this character, walks to it and takes the quest
    /// </summary>
    private bool SeekQuest(Character character, DateTime now)
    {
        if (_offerQuestId == 0)
        {
            Status = "";
            if (now < _nextGiverSearch)
                return false;

            _nextGiverSearch = now + s_giverSearchInterval;
            if (!FindOffer(character, now, Config.QuestSearchRadius, false) && !MoveOn(character, now))
                return false;
        }

        Status = $"quest {_offerQuestId}: going to take it";
        var position = character.Transform.World.Position;
        var npc = FindNpc(character, _offerNpcId);
        if (npc == null)
        {
            if (MathUtil.CalculateDistance(position, _offerPosition) > ArrivedRange)
            {
                WalkTo(_offerPosition);
                return true;
            }

            // The NPC is not where it spawns: dead, despawned or part of an event
            Skip(_offerQuestId, now);
            _offerQuestId = 0;
            return false;
        }

        if (!Approach(character, npc.Transform.World.Position, TalkDistance, TalkReach))
            return true;

        var questId = _offerQuestId;
        _offerQuestId = 0;
        if (character.CanAttack(npc))
        {
            Skip(questId, now);
            return false;
        }

        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(npc.ObjId));
        bot.Send<CSStartQuestContextPacket>(stream =>
        {
            stream.Write(questId);
            stream.WriteBc(npc.ObjId);
            stream.WriteBc(0);
            stream.Write(0u); // sphere
        });

        if (!character.Quests.HasQuest(questId))
        {
            Skip(questId, now);
            return false;
        }

        Interlocked.Increment(ref s_accepted);
        Logger.Info($"Bot {bot.Name} took quest {questId} from NPC {npc.TemplateId}");
        _questId = questId;
        _progressMark = -1;
        _nextThink = now;
        return true;
    }

    /// <summary>
    /// A bot that has done every quest around it travels to the nearest place that still has one for its level,
    /// the way a player moves on to the next village or zone
    /// </summary>
    private bool MoveOn(Character character, DateTime now)
    {
        if (Config.QuestMoveOnRadius <= Config.QuestSearchRadius || now < _nextMoveOnSearch)
            return false;

        // The whole world's quest givers are looked through, so not too often
        _nextMoveOnSearch = now + s_moveOnSearchInterval;
        if (!FindOffer(character, now, Config.QuestMoveOnRadius, true))
            return false;

        var distance = MathUtil.CalculateDistance(character.Transform.World.Position, _offerPosition);
        Interlocked.Increment(ref s_movedOn);
        Logger.Info($"Bot {bot.Name} has no quests left nearby and moves on, {distance:0} m to NPC {_offerNpcId} for quest {_offerQuestId}");
        return true;
    }

    /// <summary>
    /// Whether a bot can walk up to an NPC of this kind without being attacked by it or its guards
    /// </summary>
    private static bool IsFriendlyGiver(Character character, uint npcTemplateId)
    {
        var template = NpcManager.Instance.GetTemplate(npcTemplateId);
        if (template == null)
            return false;

        var faction = FactionManager.Instance.GetFaction(template.FactionId);
        return faction == null || character.Faction?.GetRelationState(faction) != RelationState.Hostile;
    }

    private bool FindOffer(Character character, DateTime now, float radius, bool friendlyOnly)
    {
        var world = character.ParentWorld;
        var position = character.Transform.World.Position;
        var candidates = new List<(float Distance, uint NpcId, JVector Position, List<QuestTemplate> Quests)>();

        foreach (var (npcId, quests) in BotQuestCatalog.GetGivers(world))
        {
            if (BotQuestCatalog.TryFindSpawn(world, [npcId], position, radius, out var spawn))
                candidates.Add((MathUtil.CalculateDistance(position, spawn), npcId, spawn, quests));
        }

        foreach (var candidate in candidates.OrderBy(c => c.Distance))
        {
            foreach (var template in candidate.Quests)
            {
                if (!CanTake(character, template, now, candidate.Position))
                    continue;

                // Checked last, only a few candidates get this far
                if (friendlyOnly && !IsFriendlyGiver(character, candidate.NpcId))
                    break;

                _offerQuestId = template.Id;
                _offerNpcId = candidate.NpcId;
                _offerPosition = candidate.Position;
                return true;
            }
        }

        return false;
    }

    private bool CanTake(Character character, QuestTemplate template, DateTime now, JVector giver)
    {
        if (IsSkipped(template.Id, now))
            return false;
        if (!BotQuestRules.IsLevelFit(template.Level, character.Level, Config.QuestMaxLevelsBelow))
            return false;
        if (character.Quests.HasQuest(template.Id) || character.Quests.HasQuestCompleted(template.Id))
            return false;

        foreach (var component in template.GetComponents(QuestComponentKind.Start))
        {
            if (!IsActive(component, character))
                return false;
        }

        return IsPreyThere(character, template) && IsWithinReach(character, template, giver);
    }

    /// <summary>
    /// Whether everything the quest wants killed can be met now, a quest for an event is only taken while that goes on
    /// </summary>
    private static bool IsPreyThere(Character character, QuestTemplate template)
    {
        foreach (var component in template.GetComponents(QuestComponentKind.Progress))
        {
            foreach (var act in component.ActTemplates)
            {
                var task = BotQuestRules.ObjectiveTask(template, act);
                if (task.Kind == BotQuestTaskKind.Hunt && !BotQuestCatalog.CanBeMet(character.ParentWorld, PreyOf(character.ParentWorld, task)))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether everybody the quest sends the bot to is near enough, some live on another continent and some nowhere at all
    /// </summary>
    private static bool IsWithinReach(Character character, QuestTemplate template, JVector giver)
    {
        foreach (var npcId in BotQuestRules.NpcsToVisit(template, component => IsActive(component, character)))
        {
            if (!BotQuestCatalog.TryFindSpawn(character.ParentWorld, [npcId], giver, VisitRadius, out _))
                return false;
        }

        return true;
    }

    private static HashSet<uint> PreyOf(WorldInstance world, BotQuestTask task)
    {
        if (task.TargetId != 0)
            return [task.TargetId];

        return task.GroupId != 0 ? BotQuestCatalog.GetGroupNpcs(world, task.GroupId) : BotQuestCatalog.GetDroppers(world, task.ItemId);
    }

    #endregion

    #region Doing a quest

    /// <summary>
    /// Points the brain at the NPCs to kill, and walks the bot to where they live when none is around
    /// </summary>
    private bool Hunt(Character character, Quest quest, BotQuestTask task)
    {
        var world = character.ParentWorld;
        _prey = PreyOf(world, task);

        Status = $"quest {quest.TemplateId}: hunting";
        var position = character.Transform.World.Position;

        // Prey in sight is the brain's business
        foreach (var npc in WorldManager.GetAround<Npc>(character, Config.GrindRadius))
        {
            if (npc != null && !npc.IsDead && _prey.Contains(npc.TemplateId))
            {
                HuntGround ??= position;
                return false;
            }
        }

        if (!BotQuestCatalog.TryFindSpawn(world, _prey, position, Config.QuestTravelRadius, out var ground))
        {
            // Nowhere known to go. The bot hunts where it is, and the quest is dropped if that leads nowhere.
            return false;
        }

        HuntGround = ground;
        if (MathUtil.CalculateDistance(position, ground) <= BotQuestRules.HuntReach(Config.GrindRadius, Config.Roam, Config.RoamRadius))
            return false;

        Status = $"quest {quest.TemplateId}: travelling to hunt";
        WalkTo(ground);
        return true;
    }

    /// <summary>
    /// Walks to an NPC and talks to it, or hands the quest in to it
    /// </summary>
    private bool VisitNpc(Character character, Quest quest, QuestTemplate template, BotQuestTask task, DateTime now)
    {
        var reporting = task.Kind == BotQuestTaskKind.ReportNpc;
        Status = $"quest {quest.TemplateId}: {(reporting ? "going to hand in" : "going to talk")}";

        var position = character.Transform.World.Position;
        var npc = FindNpc(character, task.TargetId);
        if (npc == null)
        {
            if (!BotQuestCatalog.TryFindSpawn(character.ParentWorld, [task.TargetId], position, VisitRadius, out var spawn)
                || MathUtil.CalculateDistance(position, spawn) <= ArrivedRange)
            {
                Abandon(character, quest.TemplateId, now, $"NPC {task.TargetId} not found");
                return false;
            }

            WalkTo(spawn);
            return true;
        }

        if (!Approach(character, npc.Transform.World.Position, TalkDistance, TalkReach))
            return true;

        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(npc.ObjId));
        if (reporting)
        {
            Report(quest, template, npc.ObjId, 0);
        }
        else
        {
            bot.Send<CSQuestTalkMadePacket>(stream =>
            {
                stream.WriteBc(npc.ObjId);
                stream.Write(quest.TemplateId);
                stream.Write(task.ComponentId);
                stream.Write(task.ActId);
            });
        }

        return true;
    }

    /// <summary>
    /// Walks to a doodad and uses it, or hands the quest in at it
    /// </summary>
    private bool VisitDoodad(Character character, Quest quest, QuestTemplate template, BotQuestTask task, DateTime now)
    {
        var reporting = task.Kind == BotQuestTaskKind.ReportDoodad;
        Status = $"quest {quest.TemplateId}: {(reporting ? "going to hand in" : "looking for an object")}";

        // The cast on the last doodad is still running
        if (character.SkillTask != null)
            return true;

        foreach (var expired in _usedDoodads.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
            _usedDoodads.Remove(expired);

        Doodad best = null;
        uint bestSkill = 0;
        var bestDistance = float.MaxValue;
        foreach (var doodad in WorldManager.GetAround<Doodad>(character, LookRadius * 2f))
        {
            if (doodad == null || doodad.TemplateId != task.TargetId || doodad.Despawn != DateTime.MinValue
                || _usedDoodads.ContainsKey(doodad.ObjId))
                continue;

            var skillId = reporting ? 0 : doodad.CurrentFuncs?.Select(BotGatherer.UseSkillOf).FirstOrDefault(id => id > 0) ?? 0;
            if (!reporting && skillId == 0)
                continue;

            var distance = character.GetDistanceTo(doodad);
            if (distance >= bestDistance)
                continue;

            best = doodad;
            bestSkill = skillId;
            bestDistance = distance;
        }

        if (best == null)
            return GoToObjects(character, quest, task, now);

        if (!Approach(character, best.Transform.World.Position, BotGatherer.UseDistance, BotGatherer.UseReach))
            return true;

        _usedDoodads[best.ObjId] = now + s_doodadCooldown;
        if (reporting)
        {
            Report(quest, template, 0, best.ObjId);
            return true;
        }

        if (!BotGatherer.EnsureLabor(character, bestSkill))
            return false;

        // Walking from one object to the next counts as progress, so without this a bot never stops trying
        if (BotQuestRules.IsFutile(_refusedUses, _uses))
        {
            Abandon(character, quest.TemplateId, now, $"object {best.TemplateId} does not help");
            return false;
        }

        _uses++;
        var result = BotGatherer.UseDoodad(character, best, bestSkill);
        if (result == SkillResult.Success)
            return true;

        _refusedUses++;
        Logger.Debug($"Bot {bot.Name} could not use doodad {best.TemplateId} for quest {quest.TemplateId}: {result}");
        return true;
    }

    /// <summary>
    /// Walks to the closest place of a doodad where the bot has not looked for one just now
    /// </summary>
    /// <returns>True while the bot is on its way</returns>
    private bool GoToObjects(Character character, Quest quest, BotQuestTask task, DateTime now)
    {
        var position = character.Transform.World.Position;
        foreach (var expired in _emptyPlaces.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
            _emptyPlaces.Remove(expired);

        foreach (var place in BotQuestCatalog.FindObjects(character.ParentWorld, task.TargetId, position, Config.QuestTravelRadius))
        {
            if (_emptyPlaces.ContainsKey(place))
                continue;

            if (MathUtil.CalculateDistance(position, place) > ArrivedRange)
            {
                Status = $"quest {quest.TemplateId}: going to an object";
                WalkTo(place);
                return true;
            }

            // Somebody else was here first
            _emptyPlaces[place] = now + s_emptyPlaceTime;
            if (++_emptyPlacesInARow < MaxEmptyPlaces)
                continue;

            Abandon(character, quest.TemplateId, now, $"object {task.TargetId} is gone everywhere");
            return false;
        }

        // Nothing is known to be placed near, some objects only appear for a while. The quest is dropped if that leads nowhere.
        return false;
    }

    private void Report(Quest quest, QuestTemplate template, uint npcObjId, uint doodadObjId)
    {
        var questId = quest.TemplateId;
        var selected = BotQuestRules.SelectedReward(template);
        bot.Send<CSCompleteQuestContextPacket>(stream =>
        {
            stream.Write(questId);
            stream.WriteBc(npcObjId);
            stream.WriteBc(doodadObjId);
            stream.Write(selected);
        });
    }

    #endregion

    /// <summary>
    /// Walks towards a point until the bot is within reach of it
    /// </summary>
    /// <returns>True once the bot is there</returns>
    private bool Approach(Character character, JVector target, float standOff, float reach)
    {
        var position = character.Transform.World.Position;
        if (MathUtil.CalculateDistance(position, target) <= reach)
        {
            _walkGoal = null;
            bot.Mover.Stop();
            return true;
        }

        WalkTo(BotSteering.ApproachPoint(position, target, standOff));
        return false;
    }

    /// <summary>
    /// Sends the bot walking, without restarting a walk that is already going to about the same place
    /// </summary>
    private void WalkTo(JVector point)
    {
        // Time spent walking is not time without progress
        _progressAt = DateTime.UtcNow;

        if (_walkGoal.HasValue && !bot.Mover.IsIdle && bot.Mover.Mode == BotMoveMode.Goto
            && MathUtil.CalculateDistance(_walkGoal.Value, point) < 2f)
            return;

        _walkGoal = point;
        bot.Mover.Goto(point);
    }

    private static Npc FindNpc(Character character, uint templateId)
    {
        Npc best = null;
        var bestDistance = float.MaxValue;
        foreach (var npc in WorldManager.GetAround<Npc>(character, LookRadius))
        {
            if (npc == null || npc.TemplateId != templateId || npc.IsDead)
                continue;

            var distance = character.GetDistanceTo(npc);
            if (distance >= bestDistance)
                continue;

            best = npc;
            bestDistance = distance;
        }

        return best;
    }

    private bool IsSkipped(uint questId, DateTime now)
    {
        return _skippedUntil.TryGetValue(questId, out var until) && until > now;
    }

    private void Skip(uint questId, DateTime now)
    {
        _skippedUntil[questId] = now + s_skipTime;
    }

    /// <summary>
    /// Gives a quest up for good, the way a player removes it from the journal
    /// </summary>
    private void Abandon(Character character, uint questId, DateTime now, string reason)
    {
        Skip(questId, now);
        if (character.Quests.HasQuest(questId))
            bot.Send<CSDropQuestContextPacket>(stream => stream.Write(questId));

        Interlocked.Increment(ref s_abandoned);
        Logger.Info($"Bot {bot.Name} gave up quest {questId}: {reason}");
        _questId = 0;
        _progressMark = -1;
        _walkGoal = null;
        _prey = s_noPrey;
        HuntGround = null;
        _nextGiverSearch = now;
    }
}
