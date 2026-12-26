using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Team;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class TeamManagerTests
{
    [Test]
    public async Task Constructor_DoesNotCallDeps()
    {
        var mockWorld = Mock.Of<IWorldManager>();
        var mockChat = Mock.Of<IChatManager>();
        var mockTeamId = Mock.Of<ITeamIdManager>();
        var manager = new TeamManager(mockWorld.Object, mockChat.Object, mockTeamId.Object);

        await Assert.That(manager).IsNotNull();
        Mock.VerifyNoOtherCalls(mockWorld);
        Mock.VerifyNoOtherCalls(mockChat);
        Mock.VerifyNoOtherCalls(mockTeamId);
    }

    [Test]
    public async Task ReplyToJoinTeam_PartyAlreadyExists_NewMemberHearsPartyChat()
    {
        var channel = new ChatChannel { ChatType = ChatType.Party };
        var mockChat = Mock.Of<IChatManager>();
        mockChat.GetPartyChat(Arg.Any<Team>(), Arg.Any<Character>()).Returns(channel);
        var manager = new TeamManager(Mock.Of<IWorldManager>().Object, mockChat.Object, Mock.Of<ITeamIdManager>().Object);
        var members = Enumerable.Range(1, 3).Select(id => new Character(new UnitCustomModelParams()) { Id = (uint)id, Name = $"Member{id}" }).ToArray();
        manager.CreateSoloTeam(members[0], true);
        var team = manager.GetActiveTeamByUnit(1);

        foreach (var member in members[1..])
        {
            manager.AskToJoin(members[0], member.Name, team.Id, true, member);
            manager.ReplyToJoinTeam(member, team.Id, true, 1, false, member.Name, false);
        }

        await Assert.That(string.Join(" ", channel.GetMembersSnapshot().Select(member => member.Name))).IsEqualTo("Member1 Member2 Member3");
    }
}
