# Playerbot features

What the server-side player bots can do, as of 2026-12-21.

Items marked **verified** were tried on a running server. Items marked **untested** build and pass their unit tests but have not been tried in game yet.

## Foundation (verified)

- Bots are real characters with their own accounts, logged in by the server without a client.
- They persist in the database and level up over time.
- They log back in automatically after a server restart.
- Load at 50 bots was about 1.6 ms per movement pass and 1.0 ms per decision pass.
- Bots with no player nearby think half as often, to save server time with a large population (untested).

## Movement

- Walk to a point, follow a player, stop (verified).
- Routes that follow the game's navigation data instead of straight lines (route fix untested).
- Roam around a home area and walk back after a death (verified).
- Sprint on long walks, stopping near the goal, in a fight or when mana runs low (untested).
- Ride a mount on long trips: call it, get on, get off near the goal or when a fight starts (untested).

## Combat

- Defend themselves, attack a target on command, and hunt on their own (verified).
- Auto attack, skill use, rest at low health, revive after death (verified).
- Skill rotations per skill tree: heals when hurt, buffs, attacks in a set order (untested).
- Learn new skills as they level (verified).
- Songs and other toggle skills: on during a fight, off afterwards or when mana runs low (untested).
- Channeled skills from the rotation table (untested).
- Health and mana potions in a fight that goes badly, food and drink between fights (untested). The game data tells what an item does, so no item list is kept.
- Buy potions, food and drink from a merchant nearby when the stock runs out, for a share of their money (untested).
- Stun, trip or silence a second enemy so there is one fight at a time (untested).
- Break free of a root, stun, sleep or silence with Bondbreaker, Shrug It Off or Liberation (untested).
- Area attacks first when several enemies are in reach, and none at all while a mob that is not in the fight stands close (untested).
- Careful pulls (untested). A mob standing alone is taken before a nearer one in a group, a crowded one is left alone, and a bot with a ranged skill opens from a distance and lets the mob come.

## Progression and gear

- Loot what they kill (verified).
- Put on better armor and weapons from their bag (untested).
- Buy better armor and weapons from merchants nearby and from buyouts at the auction house, of the armor type and kind of weapon they already use (untested).
- Keep savings of 20 silver per level that are not spent on auction house whims, and pay at most half their money for one piece of gear (untested).
- Travel to the nearest place with quests for their level once they are four levels above the mobs they fight (untested).
- Sell junk to a merchant in sight when the bag fills up (untested).
- Throw out junk when the bag is full and no merchant is near (untested).
- Never spawn without clothes (untested).

## Questing and gathering

- Take quests from NPCs, kill, talk, use objects, hand in and pick a reward (verified).
- Give up a quest that stalls and try another (verified).
- Gather wild nodes between fights (verified working, but the gathered counter showed 0; cause still open).
- Move on to a new area when they run out of quests nearby (untested).

## Social

- Accept party invites, follow and assist the party leader (verified).
- Take orders from the leader by whisper or party chat: follow, stay, attack, grind, leave, help (verified).
- Accept or decline duels, and fight them (untested).
- Accept a trade from a player standing next to them and take what they are given; say no out loud when busy (untested).

## Group play (untested)

- **Roles** from the skill trees (`PartyRoles`). Vitalism makes a healer, defense a tank, anything else a damage dealer. The leader whispers `tank`, `heal` or `dps` to change one bot, and `role` to ask.
- **Healing others** (`PartyHeal`). A bot with a heal that can be cast on others uses it on the party member with the least health, in and between fights. Healers start at `PartyHealBelowPercent`, other roles 20 lower.
- **Reviving** (`PartyRevive`). A bot with the Revive skill casts it on a dead party member once the fight is over.
- **Tanking** (`PartyTaunt`, `PartyWaitForTank`). A tank goes for a mob that is on somebody else in the party and taunts it. With a tank bot in the party the others leave an untouched mob alone.
- **Formations** (`PartyFormation`, `PartyFormationSpacing`). Close, line, wedge, circle or spread around the leader, tanks first and healers last. The leader says the word in party chat to change it.
- **Loot manners** (`PartyLootDelaySeconds`, `PartyRollGreed`). In a player's party a bot waits before it loots, so the players pick first. It answers every loot roll, rolling against a player only for gear better than what it wears. With a master looter set, only the master opens corpses.
- **Group finder** (`GroupFinder`). A bot that hears a player call for a group within `GroupFinderRadius` walks over, says its role and asks for an invite. It goes back to what it did when none comes.
- **Fight tactics** (`InterruptCasts`, `DodgeCasts`). A bot uses a stun, trip or silence on an enemy in a long cast. In a party everyone but the tank steps away from an enemy casting a skill that hits around itself. `BossRules` names, per NPC, the skills to run from and the skills to interrupt.
- **Parties of bots** (`BotGroups`). Bots that hunt near each other, of one faction and close in level, form a party for 20 to 45 minutes. One leads and keeps hunting, the others follow and fight what it fights.

## Chat (untested)

- Greet nearby players and remark on what they are doing.
- Hold short conversations with each other in faction chat and zone shout.
- Answer players' greetings, questions, group requests and whispers.
- Each bot has its own typing style: lowercase, capitalized, proper, or loud.
- Trash talk, meme lines and kill taunts.
- Event lines for duels (accepted, declined, won, lost, draw), party join and leave, close calls, level-ups, finished quests and deaths.
- Answer "where is X", "what drops X" and "who gives X" from the server's own game data, with direction and distance.

## Economy (untested)

- List items from their bag on the auction house.
- Buy and bid on lots, players' lots first.
- Empty their mailbox of auction items and money.
- Advertise some lots in trade chat.
- Walk to a merchant, auctioneer or mailbox in town when it is time, and idle there with emotes (`Errands`, `TownIdle`).

## World activities (untested)

- **Trade pack runs**: pick up a pack, carry it on foot to a trader in another zone, sell it and collect the payment mail (`PackRuns`).
- **Farming**: plant seeds on public farms, come back and harvest when they are grown; labor is kept above `LaborReserve` (`Farm`).
- **Gliders**: every bot gets a glider and glides down from heights on long trips, and sometimes for fun near players (`Gliders`).
- **Travel**: a map of towns and places built from the game data; long trips go from place to place instead of in a straight line (`Travel`).
- **Level spread**: new bots can start at a range of levels, with skill trees, gear and a place that fits their level (`SpreadLevels`, `SeedMinLevel`, `SeedMaxLevel`; default is level 1).

## PvP and survival (untested)

- Run from a fight they are losing: low health, too many attackers or a much higher enemy (`Flee`).
- Come back from a death with full health (`ReviveFullHealth`). A bot that dies `DeathLoopCount` times in `DeathLoopMinutes` stops running back: it hunts around its revive point for `DeathLoopRestMinutes` and drops its quest, or goes to its race's starting place when it died next to the revive point itself.
- A mob fighting next to a dead bot more than `StrayMobDistance` meters from where it belongs is sent home (`SendStrayMobsHome`).
- Ranged bots can step back from a melee enemy (`Kite`, off by default).
- Defend themselves against players (`PvpDefend`). Attack enemy-faction players in conflict zones only with `Pvp` on (off by default).

## Expeditions and families (untested)

- Bots found expeditions through the real party-and-fee path, fill them, and promote officers (`Expeditions`, 3 per faction by default).
- Accept expedition and family invites from players; greet, congratulate and chat in expedition and family chat when a player is a member.
- Small bot families (`Families`).

## Population

- Periodic refresh (untested). Every 6 to 24 hours a bot logs out and comes back at a higher level, with the skill trees, gear and place of that level. Nothing happens while `SeedMaxLevel` is 1, unless `RefreshGear` is on.
- `/bot add`, `/bot populate` and `/bot remove` (verified).
- `/bot seed`: bots of every playable race at their starting places, each with its own face (untested).
- Target population that the server fills by itself after a start (untested).
- Online limit with rotating sessions, so different bots are on over a day (untested).
- Load control: when the bot loops get busy, bots that no player can see move and think less often, down to `MinActivityPercent` (untested).
- Watchdog: a bot loop stuck for 30 seconds is logged with where it stopped, and shows as `STUCK` in `/bot list`.

## Admin tools

- `/bot list`: every bot and what it is doing.
- `/bot info`: counters (in several messages) for routes, quests, gathering, gear, skills, chat, auctions, mounts, gliders, flee, PvP, pack runs, deaths, parties, tactics, travel, errands, farming, levels, expeditions, population and tick cost.
- `/bot info <name>`: everything about one bot.
- `/bot login`, `logout`, `here`, `follow`, `goto`, `stop`, `attack`, `grind`.
- About 200 settings in the `Bots` config section to turn each feature on or off and tune it.

## Not built yet

- Ships and fishing.
- Crafting, including crafting a trade pack at a workbench (bots are handed the pack).
- Riding carriages and airships (bots walk).
- Saving up for a named goal such as a mount or a glider upgrade, and gardens on their own land.
- Bots offering items or money in a trade (they only receive).
- Showing up in the who list (the emulator has no who list yet).
- Boss rules for the game's own dungeons (`BossRules` is empty until someone fills in the NPC and skill ids).
- Standing behind a boss or at a set place in the room.
- Buff food and scrolls before a hard fight.
