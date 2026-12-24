using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Utils.Scripts;

namespace AAEmu.Game.Scripts.Commands;

public class TowerDef : ICommand
{
    public string[] CommandNames { get; set; } = ["towerdef", "tower_def"];

    public void OnLoad()
    {
        CommandManager.Instance.Register(CommandNames, this);
    }

    public string GetCommandLineHelp()
    {
        return "<action> <params>";
    }

    public string GetCommandHelpText()
    {
        return "list shows the rifts, open <id> and close <id> open and close one. start <id>, next <id> <step> and end <id> only send you the packet.";
    }

    public void Execute(Character character, string[] args, IMessageOutput messageOutput)
    {
        if (args.Length == 0)
        {
            CommandManager.SendDefaultHelpText(this, messageOutput);
            return;
        }

        switch (args[0].ToLower())
        {
            case "list":
                foreach (var site in TowerDefManager.Instance.Sites)
                {
                    var rift = TowerDefManager.Instance.Running.FirstOrDefault(running => running.Site.Id == site.Id);
                    var state = rift == null ? $"opens at {site.StartHour:0.0}" : $"open, wave {rift.WaveIndex + 1} of {site.Waves.Count}";
                    CommandManager.SendNormalText(this, messageOutput, $"{site.Id} {site.Title}, level {site.Level}, {state}, at {site.Places[0].X:0} {site.Places[0].Y:0}");
                }

                break;
            case "open" when args.Length > 1 && uint.TryParse(args[1], out var openId):
                CommandManager.SendNormalText(this, messageOutput, TowerDefManager.Instance.Start(openId) != null ? $"Rift {openId} is open" : $"Rift {openId} could not be opened");
                break;
            case "close" when args.Length > 1 && uint.TryParse(args[1], out var closeId):
                CommandManager.SendNormalText(this, messageOutput, TowerDefManager.Instance.Stop(closeId) ? $"Rift {closeId} is closed" : $"Rift {closeId} is not open");
                break;
            case "start":
                if (!uint.TryParse(args[1], out var startId))
                {
                    return;
                }

                var startPacket = new SCTowerDefStartPacket(new TowerDefKey { TowerDefId = startId, ZoneGroupId = 5 },
                    character.Transform.ZoneId);
                character.SendPacket(startPacket);
                break;
            case "end":
                if (!uint.TryParse(args[1], out var endId))
                {
                    return;
                }

                var endPacket = new SCTowerDefEndPacket(new TowerDefKey { TowerDefId = endId, ZoneGroupId = 5 },
                    character.Transform.ZoneId);
                character.SendPacket(endPacket);
                break;
            case "next":
                if (!uint.TryParse(args[1], out var nextId))
                {
                    return;
                }

                if (!uint.TryParse(args[2], out var step))
                {
                    return;
                }

                var nextPacket = new SCTowerDefWaveStartPacket(
                    new TowerDefKey { TowerDefId = nextId, ZoneGroupId = 5 }, character.Transform.ZoneId, step);
                character.SendPacket(nextPacket);
                break;
            default:
                CommandManager.SendErrorText(this, messageOutput, $"Unknown tower defense action {args[0]}");
                break;
        }
    }
}
