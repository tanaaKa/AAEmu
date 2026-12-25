using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Buffs;
using NLog;

namespace AAEmu.Game.Models.Game.Units;

public class CombatBuffs(BaseUnit owner)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private readonly Dictionary<SkillHitType, List<CombatBuffTemplate>> _cbuffsByHitType = [];
    // Buffs are added and removed from several threads, and a triggered buff can add combat buffs of its own
    private readonly object _lock = new();

    public void AddCombatBuffs(uint buffId)
    {
        var buffsToAdd = SkillManager.Instance.GetCombatBuffs(buffId);

        lock (_lock)
        {
            foreach (var buffToAdd in buffsToAdd)
            {
                if (!_cbuffsByHitType.ContainsKey(buffToAdd.HitType))
                    _cbuffsByHitType.Add(buffToAdd.HitType, []);
                _cbuffsByHitType[buffToAdd.HitType].Add(buffToAdd);
            }
        }
    }

    public void RemoveCombatBuff(uint buffId)
    {
        var buffsToRemove = SkillManager.Instance.GetCombatBuffs(buffId);

        lock (_lock)
        {
            foreach (var buffToRemove in buffsToRemove)
            {
                if (_cbuffsByHitType.TryGetValue(buffToRemove.HitType, out var value))
                    value.Remove(buffToRemove);
            }
        }
    }

    public void TriggerCombatBuffs(BaseUnit attacker, BaseUnit receiver, SkillHitType type, bool isHeal)
    {
        if (owner is not Unit unit)
            return;

        // A copy, taken under the lock: adding a buff below can change the list, and must not run inside the lock
        CombatBuffTemplate[] buffs;
        lock (_lock)
        {
            if (!_cbuffsByHitType.TryGetValue(type, out var current) || current.Count == 0)
                return;
            buffs = current.ToArray();
        }

        foreach (var cb in buffs)
        {
            // // var caster = unit;
            // // var target = attacker;
            // // if (cb.BuffFromSource)
            // //     caster = attacker;
            // // if (cb.BuffToSource)
            // //     target = unit;
            //
            // // TODO: Gotta figure out how to tell if it should be applied on getting hit, or on hitting
            // var source = (Unit)_owner;
            // var target = (Unit)_owner;
            // if (IsDefendedAttack)
            // {
            //    if (cb.BuffToSource)
            //        target = attacker;
            //    if (cb.BuffFromSource)
            //        source = attacker;
            // }
            // else
            // {
            //     if (cb.BuffToSource)
            //         target = (Unit)_owner;
            //     if (cb.BuffFromSource)
            //         source = (Unit)_owner;
            // }

            if (cb.IsHealSpell != isHeal)
                continue;

            // If BTS and we're not attacking, doesn't apply
            if (cb.BuffToSource && owner != attacker)
                continue;
            // If not BTS and we're attacking, doesn't apply
            if (!cb.BuffToSource && owner == attacker)
                continue;

            var target = unit;
            var source = unit;

            Logger.Debug("[{0}, Req:{1}] BTS: {2} BFS: {3} HT: {4}", cb.BuffId, cb.ReqBuffId, cb.BuffToSource, cb.BuffFromSource, cb.HitType);

            var buffTempl = SkillManager.Instance.GetBuffTemplate(cb.BuffId);
            //if (cb.BuffToSource)
            if (!owner.Buffs.CheckBuffImmune(cb.BuffId))
                owner.Buffs.AddBuff(new Buff(target, source, new SkillCasterUnit(source.ObjId), buffTempl, null, DateTime.UtcNow));
        }
    }
}
