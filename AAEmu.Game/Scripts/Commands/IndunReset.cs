using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Utils.Scripts;

namespace AAEmu.Game.Scripts.Commands;

/// <summary>
/// Gives a player all dungeon entries back, for every dungeon. The player may be offline.
/// </summary>
public class IndunReset : ICommand
{
    public string[] CommandNames { get; set; } = ["indunreset", "indun_reset"];

    public void OnLoad()
    {
        CommandManager.Instance.Register(CommandNames, this);
    }

    public string GetCommandLineHelp()
    {
        return "[player]";
    }

    public string GetCommandHelpText()
    {
        return "Resets the dungeon entry limit for yourself or for another player.";
    }

    public void Execute(Character character, string[] args, IMessageOutput messageOutput)
    {
        var targetId = character.Id;
        var targetName = character.Name;
        if (args.Length > 0)
        {
            targetName = args[0].NormalizeName();
            targetId = NameManager.Instance.GetCharacterId(targetName);
            if (targetId == 0)
            {
                CommandManager.SendErrorText(this, messageOutput, $"There is no player named {targetName}");
                return;
            }
        }

        IndunManager.Instance.ClearEntryHistory(targetId);
        CommandManager.SendNormalText(this, messageOutput, $"Reset the dungeon entries of {targetName}");
    }
}
