using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.AI.Enums;
using AAEmu.Game.Models.Game.AI.v2.Controls;
using AAEmu.Game.Models.Game.AI.v2.Params;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.Game.Units.Route;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.AI.v2.Behaviors.Common;

public class RunCommandSetBehavior : BaseCombatBehavior
{
    // How far an NPC walks off when it should leave and nobody knows where to
    private const float WayOutLength = 25f;
    private const float LongestWayOut = 50f;
    private const float WayOutSample = 2f;
    private const float SteepestSample = 1.5f;

    public override void Enter()
    {
        Ai.Owner.CurrentGameStance = GameStanceType.Combat;
        Ai.Owner.CurrentAlertness = MoveTypeAlertness.Combat;
    }

    public override void Tick(TimeSpan delta)
    {
        // If everything is executed, and still time remaining, wait for it before going back to Neutral
        if (Ai.AiCurrentCommandRunTime > TimeSpan.Zero)
        {
            Ai.AiCurrentCommandRunTime -= delta;
            return;
        }

        // If there are commands in the AI Command queue, execute those first
        var command = Ai.AiCurrentCommand;
        if (command == null && Ai.AiCommandsQueue.TryDequeue(out command))
        {
            Ai.AiCurrentCommand = command;
            Ai.AiCurrentCommandStartTime = DateTime.UtcNow;
        }

        if (command != null)
        {
            TickCurrentAiCommand(command, delta);
            return;
        }

        Ai.GoToIdle();
        // Ai.GoToDefaultBehavior();
    }

    public override void Exit()
    {
        //
    }

    /// <summary>
    /// Ticks the current AI command
    /// </summary>
    /// <param name="aiCommand"></param>
    /// <param name="delta"></param>
    /// <exception cref="NotSupportedException"></exception>
    private void TickCurrentAiCommand(AiCommands aiCommand, TimeSpan delta)
    {
        if (Ai.AiCurrentCommandRunTime < TimeSpan.Zero)
        {
            Ai.AiCurrentCommand = null;
            Ai.AiCurrentCommandRunTime = TimeSpan.Zero;
            return;
        }

        // Check if we're still waiting
        if (Ai.AiCurrentCommandRunTime > TimeSpan.Zero)
        {
            Ai.AiCurrentCommandRunTime -= delta;
            return;
        }

        Logger.Debug($"{Ai.Owner.ObjId} ({Ai.Owner.TemplateId}) executing AI Command: {aiCommand.CmdId}, CommandSet: {aiCommand.CmdSetId}, P1: {aiCommand.Param1}, P2: {aiCommand.Param2}");
        // Execute command
        switch (aiCommand.CmdId)
        {
            case AiCommandCategory.FollowUnit:
                Logger.Warn($"AI Command: {aiCommand.CmdId} not implemented, NPC {Ai.Owner.ObjId} ({Ai.Owner.TemplateId}), CommandSet {aiCommand.CmdSetId}, P1 {aiCommand.Param1}, P2 {aiCommand.Param2}");
                break;
            case AiCommandCategory.FollowPath:
                FollowPath(aiCommand);
                break;
            case AiCommandCategory.UseSkill:
                Ai.AiSkillId = aiCommand.Param1;
                var owner = Ai.Owner; // capture once to avoid race with concurrent unit despawn
                var skillTemplate = SkillManager.Instance.GetSkillTemplate(Ai.AiSkillId);
                if (owner != null && skillTemplate != null && owner.UseSkill(Ai.AiSkillId, owner.CurrentTarget as Unit ?? owner) == SkillResult.Success)
                {
                    var coolDown = SkillManager.GetAttackDelay(skillTemplate, owner, false, 0.0);
                    Ai.AiCurrentCommandRunTime = TimeSpan.FromMilliseconds(coolDown);
                }
                break;
            case AiCommandCategory.Timeout:
                Ai.AiTimeOut = aiCommand.Param1;
                // The data has seconds, except for a single 1500
                Ai.AiCurrentCommandRunTime = Ai.AiTimeOut < 1000 ? TimeSpan.FromSeconds(Ai.AiTimeOut) : TimeSpan.FromMilliseconds(Ai.AiTimeOut);
                break;
            default:
                throw new NotSupportedException(nameof(aiCommand.CmdId));
        }

        /*
        if (!string.IsNullOrEmpty(Ai.AiFileName))
        {
            if (Ai.Owner.IsInPatrol) { return; }

            Ai.Owner.IsInPatrol = true;
            Ai.Owner.Simulation.RunningMode = false;
            Ai.Owner.Simulation.Cycle = false;
            Ai.Owner.Simulation.MoveToPathEnabled = false;
            Ai.Owner.Simulation.MoveFileName = Ai.AiFileName;
            Ai.Owner.Simulation.MoveFileName2 = Ai.AiFileName2;
            Ai.Owner.Simulation.GoToPath(Ai.Owner, true, Ai.AiSkillId, Ai.AiTimeOut);
        }
        */

        if (Ai.AiCurrentCommandRunTime == TimeSpan.Zero)
            Ai.AiCurrentCommandRunTime = TimeSpan.FromSeconds(-1);
    }

    /// <summary>
    /// Sends the NPC along the route a command names
    /// </summary>
    /// <param name="aiCommand"></param>
    private void FollowPath(AiCommands aiCommand)
    {
        var pathType = (PathType)aiCommand.Param1;
        var points = string.IsNullOrEmpty(aiCommand.Param2) ? [] : AiPathsManager.Instance.LoadAiPathPoints(aiCommand.Param2);
        if (points.Count == 0)
        {
            if (!string.IsNullOrEmpty(aiCommand.Param2))
                Simulation.WarnMissingPath(aiCommand.Param2);

            // Without a route the rest of the commands still runs
            if (pathType != PathType.Remove)
                return;

            points = FindWayOut();
        }

        if (pathType == PathType.Idle)
            Ai.AiFileName = aiCommand.Param2;
        else
            Ai.AiFileName2 = aiCommand.Param2;

        var endAction = pathType switch
        {
            PathType.Remove => AiPathPointAction.Despawn,
            PathType.Loop => AiPathPointAction.None,
            _ => AiPathPointAction.ReturnToCommandSet
        };

        // Walking speed belongs to the relaxed stance
        Ai.Owner.CurrentGameStance = GameStanceType.Relaxed;
        Ai.PathHandler.StartRoute(points, endAction, pathType == PathType.Loop);
        Ai.GoToFollowPath();
    }

    /// <summary>
    /// Finds a short way to walk off for an NPC that should leave but has no route
    /// </summary>
    /// <returns>The way, or nothing when the NPC cannot walk anywhere from here</returns>
    private List<AiPathPoint> FindWayOut()
    {
        var world = Ai.Owner.ParentWorld?.Template;
        if (world == null)
            return [];

        const int Directions = 8;
        var from = Ai.Owner.Transform.World.Position;
        var first = Random.Shared.Next(Directions);
        for (var i = 0; i < Directions; i++)
        {
            var (sin, cos) = MathF.SinCos((first + i) * MathF.Tau / Directions);
            var goal = new JVector(from.X + cos * WayOutLength, from.Y + sin * WayOutLength, from.Z);
            goal.Z = world.Floor.GetFloor(goal.X, goal.Y, goal.Z, FloorContext.Move);
            var route = world.NavMesh.Find(from, goal);
            if (route.Kind is not (NavRouteKind.Straight or NavRouteKind.Complete))
                continue;

            if (WalkableWay(world.Floor, from, route.Points) is { } way)
                return way;
        }

        return [];
    }

    /// <summary>
    /// Puts a route on the ground and checks that it is neither long nor steep, an NPC hardly gets up a slope
    /// </summary>
    /// <returns>The way, or null when it is not fit to walk</returns>
    private static List<AiPathPoint> WalkableWay(FloorQuery floor, JVector from, IEnumerable<JVector> points)
    {
        var way = new List<AiPathPoint>();
        var length = 0f;
        var last = from;
        foreach (var point in points)
        {
            var flat = new JVector(point.X - last.X, point.Y - last.Y, 0);
            var distance = flat.Length();
            length += distance;
            if (length > LongestWayOut)
                return null;

            var steps = Math.Max(1, (int)MathF.Ceiling(distance / WayOutSample));
            var start = last;
            for (var i = 1; i <= steps; i++)
            {
                var place = start + flat * ((float)i / steps);
                place.Z = floor.GetFloor(place.X, place.Y, last.Z + 1f, FloorContext.Move);
                if (MathF.Abs(place.Z - last.Z) > SteepestSample)
                    return null;

                last = place;
            }

            way.Add(new AiPathPoint { Position = last, Action = AiPathPointAction.None, Param = string.Empty });
        }

        return way.Count > 0 ? way : null;
    }
}
