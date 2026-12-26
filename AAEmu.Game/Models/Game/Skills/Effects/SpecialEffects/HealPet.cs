using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Static;

namespace AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

public class HealPet : SpecialEffectAction
{
    /// <summary>
    /// Heals a pet or mount, also one that died
    /// </summary>
    /// <param name="value1">Health it gets back, in percent</param>
    /// <param name="value2">Mana it gets back, in percent</param>
    public override void Execute(BaseUnit caster,
        SkillCaster casterObj,
        BaseUnit target,
        SkillCastTarget targetObj,
        CastAction castObj,
        Skill skill,
        SkillObject skillObject,
        DateTime time,
        int value1,
        int value2,
        int value3,
        int value4)
    {
        if (caster is Character) { Logger.Debug("Special effects: HealPet value1 {0}, value2 {1}, value3 {2}, value4 {3}", value1, value2, value3, value4); }

        if (target is not Units.Mate mate)
            return;

        var oldHp = mate.Hp;
        mate.Hp = Restore(oldHp, mate.MaxHp, value1);
        mate.Mp = Restore(mate.Mp, mate.MaxMp, value2);
        mate.BroadcastPacket(new SCUnitPointsPacket(mate.ObjId, mate.Hp, mate.Mp), true);
        mate.PostUpdateCurrentHp(mate, oldHp, mate.Hp, KillReason.Unknown);
    }

    internal static int Restore(int points, int max, int percent)
    {
        return Math.Min(max, Math.Max(0, points) + (int)(max * (long)percent / 100));
    }
}
