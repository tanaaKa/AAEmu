using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Decides what a bot fights. It picks a target, has the mover run to it, attacks, and revives the bot after a death.
/// Walking itself stays in <see cref="BotMover"/>.
/// </summary>
public class BotBrain(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Skill id of the basic melee swing every character has</summary>
    private const uint MeleeAttackSkillId = 2;

    /// <summary>Reach of a melee swing when the weapon does not say, in meters</summary>
    private const float DefaultAttackRange = 3f;

    /// <summary>How far around itself a bot looks for NPCs that are attacking it, in meters</summary>
    private const float DefendRadius = 30f;

    private static readonly TimeSpan s_scanInterval = TimeSpan.FromSeconds(1);

    /// <summary>A skill the server refused is left alone for this long, so a skill the bot cannot use is not retried every tick</summary>
    private static readonly TimeSpan s_skillBackoff = TimeSpan.FromSeconds(4);

    /// <summary>Wait between a kill and picking up its loot, the loot is created just after the death</summary>
    private static readonly TimeSpan s_lootDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>Learnable skills per skill tree, lowest required tree level first. Built on first use.</summary>
    private static Dictionary<AbilityType, List<Skills.Templates.SkillTemplate>> s_learnableSkills;

    private readonly object _lock = new();
    private readonly Dictionary<uint, DateTime> _skillBackoffUntil = [];
    private readonly List<(Unit Corpse, DateTime At)> _lootQueue = [];
    private Unit _target;
    private DateTime _nextScan;
    private DateTime _diedAt;
    private bool _resting;
    private int _skillsLearnedAtLevel = -1;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// When set, the bot looks for hostile NPCs around it and kills them one after another
    /// </summary>
    public bool Grind { get; set; }

    /// <summary>
    /// What the bot is fighting right now, null when it is not fighting
    /// </summary>
    public Unit Target => _target;

    /// <summary>
    /// Orders the bot to fight a unit
    /// </summary>
    /// <returns>False if the bot is not able to attack that unit</returns>
    public bool Attack(Unit target)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null || !IsValidTarget(character, target))
                return false;

            SetTarget(character, target);
            return true;
        }
    }

    /// <summary>
    /// Drops the current target and stops looking for new ones. The bot still defends itself.
    /// </summary>
    public void StopCombat()
    {
        lock (_lock)
        {
            Grind = false;
            var character = bot.Character;
            if (character != null)
                ClearTarget(character);
        }
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world. Takes no lock, see <see cref="BotMover.Reset"/>.
    /// </summary>
    public void Reset()
    {
        _target = null;
        _diedAt = default;
        _resting = false;
        _skillsLearnedAtLevel = -1;
        Grind = false;
    }

    /// <summary>
    /// Advances the bot's fight by one tick
    /// </summary>
    public void Update()
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null)
                return;

            var now = DateTime.UtcNow;
            if (character.IsDead)
            {
                HandleDeath(character, now);
                return;
            }

            _diedAt = default;

            bot.Social.Update(character);

            if (_target != null && !IsValidTarget(character, _target))
            {
                // A target that died was most likely killed by the bot, its loot is picked up a moment later
                if (_target.IsDead && Config.Loot)
                    _lootQueue.Add((_target, now + s_lootDelay));
                ClearTarget(character);
            }

            Loot(now);

            if (_target == null && now >= _nextScan)
            {
                _nextScan = now + s_scanInterval;
                LearnSkills(character);
                UpdateResting(character);
                var found = FindTarget(character);
                if (found != null)
                    SetTarget(character, found);
            }

            if (_target != null)
                Fight(character, _target, now);
        }
    }

    private void HandleDeath(Character character, DateTime now)
    {
        if (_diedAt == default)
        {
            _diedAt = now;
            ClearTarget(character);
            Logger.Info($"Bot {bot.Name} died");
            return;
        }

        if (now - _diedAt < TimeSpan.FromSeconds(Config.ReviveDelaySeconds))
            return;

        _diedAt = default;

        // A client revives at the nearest return point and then moves itself there. The bot has to do both halves.
        var portal = PortalManager.Instance.GetClosestReturnPortal(character);
        if (!bot.Send<CSResurrectCharacterPacket>(stream => stream.Write(false)))
            return;

        BotManager.Instance.Teleport(bot, portal.X, portal.Y, portal.Z);
        Logger.Info($"Bot {bot.Name} revived");
    }

    /// <summary>
    /// Takes everything from the corpses that are due, the same way a client does with "loot all"
    /// </summary>
    private void Loot(DateTime now)
    {
        for (var i = _lootQueue.Count - 1; i >= 0; i--)
        {
            var (corpse, at) = _lootQueue[i];
            if (at > now)
                continue;

            _lootQueue.RemoveAt(i);
            if (corpse.ObjId == 0)
                continue;

            bot.Send<CSLootOpenBagPacket>(stream =>
            {
                stream.WriteBc(corpse.ObjId);
                stream.WriteBc(0);
                stream.Write(true); // loot all
            });

            // Called directly, the close packet handler logs a warning for every use
            corpse.LootingContainer?.CloseBag(bot.Character, 0, Items.Loots.LootOwnerType.Npc, corpse.ObjId, 0);
        }
    }

    /// <summary>
    /// A grinding bot that is badly hurt stops picking fights until it has recovered
    /// </summary>
    private void UpdateResting(Character character)
    {
        var health = character.Hpp;
        var mana = character.MaxMp > 0 ? character.Mp * 100 / character.MaxMp : 100;

        if (_resting)
            _resting = health < Config.RestUntilPercent || mana < Config.RestUntilPercent;
        else
            _resting = health < Config.RestBelowPercent;
    }

    /// <summary>
    /// Spends free skill points after a level up, on the skills of the bot's skill trees in the order they unlock
    /// </summary>
    private void LearnSkills(Character character)
    {
        if (!Config.LearnSkills)
            return;

        AbilityType[] trees = [character.Ability1, character.Ability2, character.Ability3];

        // Skill points come with character levels and skills unlock with tree levels, so either one changing is worth a look
        var progress = (int)character.Level;
        foreach (var tree in trees)
        {
            if (tree != AbilityType.None)
                progress += character.GetAbLevel(tree);
        }

        if (_skillsLearnedAtLevel == progress)
            return;
        _skillsLearnedAtLevel = progress;

        s_learnableSkills ??= SkillManager.Instance.GetSkillTemplates()
            .Where(t => t.NeedLearn && t.Show && t.AbilityId != AbilityType.General && t.AbilityId != AbilityType.None)
            .GroupBy(t => t.AbilityId)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.AbilityLevel).ThenBy(t => t.Id).ToList());

        foreach (var tree in trees)
        {
            if (tree == AbilityType.None || !s_learnableSkills.TryGetValue(tree, out var skills))
                continue;

            var treeLevel = character.GetAbLevel(tree);
            foreach (var template in skills)
            {
                if (template.AbilityLevel > treeLevel)
                    break;
                if (character.Skills.Skills.ContainsKey(template.Id))
                    continue;

                // The handler checks the skill points itself and does nothing when there are not enough left
                var before = character.Skills.Skills.Count;
                bot.Send<CSLearnSkillPacket>(stream => stream.Write(template.Id));
                if (character.Skills.Skills.Count > before)
                    Logger.Info($"Bot {bot.Name} learned skill {template.Id}");
            }
        }
    }

    private void Fight(Character character, Unit target, DateTime now)
    {
        var attackRange = GetAttackRange(character);
        bot.Mover.Chase(target, BotSteering.ChaseRange(attackRange));

        var distance = character.GetDistanceTo(target);
        if (distance > attackRange)
            return;

        var caster = new SkillCasterUnit(character.ObjId);
        var castTarget = new SkillCastUnitTarget(target.ObjId);
        var skillObject = SkillObject.GetByType(SkillObjectType.None);

        if (!character.IsAutoAttack && character.AutoAttackTask == null)
        {
            // Same steps as CSStartSkillPacket takes for a basic attack. The handler is not used here because it
            // sleeps 100 ms on every call, which would stall the tick for all bots.
            var swing = new Skill(SkillManager.Instance.GetSkillTemplate(MeleeAttackSkillId));
            if (swing.Use(character, caster, castTarget, skillObject, false, out _) == SkillResult.Success)
            {
                character.IsAutoAttack = true;
                character.StartAutoSkill(swing);
            }
        }

        UseSkill(character, caster, castTarget, skillObject, distance, attackRange, now);
    }

    /// <summary>
    /// Uses the first learned attack skill that is ready and in range
    /// </summary>
    private void UseSkill(Character character, SkillCaster caster, SkillCastTarget castTarget, SkillObject skillObject,
        float distance, float attackRange, DateTime now)
    {
        if (character.SkillTask != null || character.GlobalCooldown >= now)
            return;

        foreach (var learned in character.Skills.Skills.Values.ToList())
        {
            var template = learned.Template;
            if (template == null || !IsSimpleAttackSkill(template))
                continue;
            if (!BotSteering.InSkillRange(distance, template.MinRange, template.MaxRange, attackRange))
                continue;
            if (template.CooldownTime > 0 && character.Cooldowns.CheckCooldown(template.Id))
                continue;
            if (_skillBackoffUntil.TryGetValue(template.Id, out var until) && until > now)
                continue;

            var skill = new Skill(template, character);
            var result = skill.Use(character, caster, castTarget, skillObject, false, out _);
            if (result == SkillResult.Success)
                return;

            _skillBackoffUntil[template.Id] = now + s_skillBackoff;
        }
    }

    /// <summary>
    /// Only skills aimed at one enemy are used for now. Ground targets, toggles and channels need more than a target id.
    /// </summary>
    private static bool IsSimpleAttackSkill(Skills.Templates.SkillTemplate template)
    {
        return template.TargetType == SkillTargetType.Hostile
               && template.TargetSelection == SkillTargetSelection.Target
               && template.ToggleBuffId == 0
               && template.ChannelingTime == 0
               && template.Id > 4;
    }

    private static float GetAttackRange(Character character)
    {
        var weapon = character.Equipment?.GetItemBySlot((int)EquipmentItemSlot.Mainhand);
        if (weapon?.Template is WeaponTemplate { HoldableTemplate.MaxRange: > 0 } weaponTemplate)
            return weaponTemplate.HoldableTemplate.MaxRange;

        return DefaultAttackRange;
    }

    /// <summary>
    /// The party leader's target comes first, then NPCs that are already attacking the bot,
    /// then, when grinding, the nearest hostile NPC
    /// </summary>
    private Unit FindTarget(Character character)
    {
        // In a party the leader's fight comes first
        var assist = bot.Social.GetAssistTarget();
        if (assist != null && IsValidTarget(character, assist))
            return assist;

        var radius = Grind ? MathF.Max(DefendRadius, Config.GrindRadius) : DefendRadius;
        var nearby = WorldManager.GetAround<Npc>(character, radius);

        Npc attacker = null;
        Npc prey = null;
        var attackerDistance = float.MaxValue;
        var preyDistance = float.MaxValue;

        foreach (var npc in nearby)
        {
            if (!IsValidTarget(character, npc))
                continue;

            var distance = character.GetDistanceTo(npc);
            if (npc.CurrentTarget?.ObjId == character.ObjId)
            {
                if (distance < attackerDistance)
                {
                    attacker = npc;
                    attackerDistance = distance;
                }
            }
            else if (Grind && !_resting && distance <= Config.GrindRadius && distance < preyDistance
                     && npc.Level <= character.Level + Config.GrindMaxLevelAbove)
            {
                prey = npc;
                preyDistance = distance;
            }
        }

        return (Unit)attacker ?? prey;
    }

    private static bool IsValidTarget(Character character, Unit target)
    {
        if (target == null || target.IsDead || target.Hp <= 0 || target.ObjId == 0)
            return false;
        if (target.Transform.InstanceId != character.Transform.InstanceId)
            return false;
        if (character.GetDistanceTo(target) > Config.LeashDistance)
            return false;

        return character.CanAttack(target);
    }

    private void SetTarget(Character character, Unit target)
    {
        _target = target;
        _skillBackoffUntil.Clear();
        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(target.ObjId));
    }

    private void ClearTarget(Character character)
    {
        bot.Mover.StopChase();
        if (_target == null && character.CurrentTarget == null)
            return;

        _target = null;
        character.StopAutoSkill(character);
        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(0));
    }
}
