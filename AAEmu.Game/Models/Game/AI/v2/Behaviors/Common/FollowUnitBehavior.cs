using AAEmu.Game.Models.Game.AI.v2.Controls;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Units.Movements;

namespace AAEmu.Game.Models.Game.AI.v2.Behaviors.Common;

public class FollowUnitBehavior : BaseCombatBehavior
{
    private const float LostRange = 80f;
    private bool _enter;

    public override void Enter()
    {
        Ai.Owner.CurrentGameStance = GameStanceType.Relaxed;
        Ai.Owner.CurrentAlertness = MoveTypeAlertness.Idle;
        _enter = true;
    }

    public override void Tick(TimeSpan delta)
    {
        if (!_enter)
            return;

        // Following a player ends with the quest it was for, and the NPC returns to its place
        if (Ai.FollowQuestId > 0 && Ai.AiFollowUnitObj is Character character &&
            (!character.Quests.HasQuest(Ai.FollowQuestId) || Ai.Owner.GetDistanceTo(character) > LostRange))
        {
            AiPathHandler.RemoveOwner(Ai.Owner);
            return;
        }

        if (!UpdateTarget())
            Ai.Owner.SetTarget(null);

        if (CheckAggression())
            return;

        if (CheckAlert())
            return;

        if (Ai.AiFollowUnitObj == null || Ai.AiFollowUnitObj.Hp <= 0 || Ai.AiFollowUnitObj.IsDead)
        {
            Ai.AiFollowUnitObj = null;
            Ai.GoToIdle();
            return;
        }

        var targetDistance = Ai.Owner.GetDistanceTo(Ai.AiFollowUnitObj, true);

        var followSpeedMultiplier = (float)Math.Min(5.0, targetDistance / 1.5);

        var moveSpeed = Ai.GetRealMovementSpeed(Ai.Owner.BaseMoveSpeed) * followSpeedMultiplier;
        var moveFlags = Ai.GetRealMovementFlags(moveSpeed);
        moveSpeed *= StepSeconds(delta);
        Ai.Owner.MoveTowards(Ai.AiFollowUnitObj.Transform.World.Position, (float)moveSpeed, moveFlags);
        Ai.IdlePosition = Ai.Owner.Transform.World.Position;
    }

    public override void Exit()
    {
        _enter = false;
    }
}
