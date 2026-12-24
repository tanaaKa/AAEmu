using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.Skills;

public class SkillModifiers
{
    private readonly Dictionary<uint, List<SkillModifier>> _modifiersBySkillId = [];
    private readonly Dictionary<uint, List<SkillModifier>> _modifiersByTagId = [];
    // Buffs add and remove modifiers while skills of the same unit read them on another thread
    private readonly object _lock = new();

    public double ApplyModifiers(Skill skill, SkillAttribute attribute, double baseValue)
    {
        // Most units have no modifiers for most of their skills
        List<SkillModifier> modifiers = null;
        lock (_lock)
        {
            if (_modifiersBySkillId.Count == 0 && _modifiersByTagId.Count == 0)
                return baseValue;

            Collect(GetModifiersForSkillId(skill.Template.Id), attribute, ref modifiers);
            if (modifiers is { Count: > 1 })
                modifiers = modifiers.OrderBy(mod => mod.UnitModifierType).ToList();

            foreach (var tag in SkillManager.Instance.GetSkillTags(skill.Template.Id))
                Collect(GetModifiersForTagId(tag), attribute, ref modifiers);
        }

        if (modifiers == null)
            return baseValue;

        var endValue = baseValue;

        foreach (var modifier in modifiers)
        {
            switch (modifier.UnitModifierType)
            {
                case UnitModifierType.Percent:
                    endValue += endValue * (modifier.Value / 100.0f);
                    break;
                case UnitModifierType.Value:
                    endValue += modifier.Value;
                    break;
            }
        }

        return endValue;
    }

    private static void Collect(List<SkillModifier> from, SkillAttribute attribute, ref List<SkillModifier> to)
    {
        if (from == null)
            return;

        foreach (var modifier in from)
            if (modifier != null && modifier.SkillAttribute == attribute)
                (to ??= []).Add(modifier);
    }

    public List<SkillModifier> GetModifiersForSkillIdWithAttribute(uint skillId, SkillAttribute attribute)
    {
        lock (_lock)
        {
            var modifiers = GetModifiersForSkillId(skillId);
            if (modifiers == null) return [];
            return modifiers.Where(mod => mod != null && mod.SkillAttribute == attribute).ToList();
        }
    }

    public List<SkillModifier> GetModifiersForTagIdWithAttribute(uint tagId, SkillAttribute attribute)
    {
        lock (_lock)
        {
            var modifiers = GetModifiersForTagId(tagId);
            if (modifiers == null) return [];
            return modifiers.Where(mod => mod != null && mod.SkillAttribute == attribute).ToList();
        }
    }

    public List<SkillModifier> GetModifiersForSkillId(uint skillId)
    {
        if (_modifiersBySkillId.TryGetValue(skillId, out var id))
            return id;
        return null;
    }

    public List<SkillModifier> GetModifiersForTagId(uint tagId)
    {
        if (_modifiersByTagId.TryGetValue(tagId, out var id))
            return id;
        return null;
    }

    public void AddModifiers(uint ownerId)
    {
        var modifiers = SkillManager.Instance.GetModifiersByOwnerId(ownerId);
        if (modifiers != null)
        {
            foreach (var modifier in modifiers)
            {
                AddModifier(modifier);
            }
        }
    }

    public void RemoveModifiers(uint ownerId)
    {
        var modifiers = SkillManager.Instance.GetModifiersByOwnerId(ownerId);
        foreach (var modifier in modifiers)
        {
            RemoveModifier(modifier);
        }
    }

    public void AddModifier(SkillModifier modifier)
    {
        lock (_lock)
        {
            if (modifier.SkillId > 0)
            {
                if (!_modifiersBySkillId.ContainsKey(modifier.SkillId))
                    _modifiersBySkillId.Add(modifier.SkillId, []);
                _modifiersBySkillId[modifier.SkillId].Add(modifier);
            }

            if (modifier.TagId > 0)
            {
                if (!_modifiersByTagId.ContainsKey(modifier.TagId))
                    _modifiersByTagId.Add(modifier.TagId, []);
                _modifiersByTagId[modifier.TagId].Add(modifier);
            }
        }
    }

    public void RemoveModifier(SkillModifier modifier)
    {
        lock (_lock)
        {
            if (_modifiersBySkillId.TryGetValue(modifier.SkillId, out var skillsById))
                skillsById.Remove(modifier);

            if (_modifiersByTagId.TryGetValue(modifier.TagId, out var skillsByTag))
                skillsByTag.Remove(modifier);
        }
    }
}
