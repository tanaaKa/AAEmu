using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.AI.Enums;
using AAEmu.Game.Models.Game.AI.v2.Controls;
using AAEmu.Game.Models.Game.AI.v2.Params;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.Game.Units.Route;

namespace AAEmu.Game.Models.Game.AI.v2.Behaviors.Common;

public class RunCommandSetBehavior : BaseCombatBehavior
{
    // What the client scripts call the kinds of routes
    private const uint PathTypeIdle = 1;
    private const uint PathTypeRemove = 2;
    private const uint PathTypeLoop = 3;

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
        var points = string.IsNullOrEmpty(aiCommand.Param2) ? [] : AiPathsManager.Instance.LoadAiPathPoints(aiCommand.Param2);
        if (points.Count == 0)
        {
            // Without a route the rest of the commands still runs
            Simulation.WarnMissingPath(aiCommand.Param2);
            return;
        }

        if (aiCommand.Param1 == PathTypeIdle)
            Ai.AiFileName = aiCommand.Param2;
        else
            Ai.AiFileName2 = aiCommand.Param2;

        var endAction = aiCommand.Param1 switch
        {
            PathTypeRemove => AiPathPointAction.Despawn,
            PathTypeLoop => AiPathPointAction.None,
            _ => AiPathPointAction.ReturnToCommandSet
        };

        // Walking speed belongs to the relaxed stance
        Ai.Owner.CurrentGameStance = GameStanceType.Relaxed;
        Ai.PathHandler.StartRoute(points, endAction, aiCommand.Param1 == PathTypeLoop);
        Ai.GoToFollowPath();
    }
}
