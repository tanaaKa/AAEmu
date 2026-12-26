# AAEmu playerbots implementation plan

Bots run inside `AAEmu.Game` as ordinary `Character` objects that own a `GameConnection` with no socket behind it. Real players see them as players. This is the model cmangos playerbots use.

- Base commit: `develop` at `7af74fc` (2026-12-21)
- Work branch: `feature/playerbots`
- Target client: ArcheAge 1.2
- Status (2026-12-24): phases 0 to 6 are done and run on the server. Phase 7 is written except for what the emulator itself lacks. Phase 8 goes on. See "Progress" below, and `FEATURES.md` for what was tried in game.
- Scope: a local project. No contribution to AAEmu is planned. The AAEmu remote is named `upstream`, is fetch-only (push URL disabled), and is used to pull fixes.

## Progress

### Phase 1, written 2026-12-21, verified in game 2026-12-21

| File | What it does |
| --- | --- |
| `AAEmu.Game/Models/Game/Bots/BotSession.cs` | `ISession` with no socket. Counts and drops outgoing packets, optional `PacketSink`, `Closed` event. |
| `AAEmu.Game/Models/Game/Bots/Bot.cs` | Name, character id, account id, connection. `Send<TPacket>(writeBody)` runs a real client packet handler on the bot's connection. |
| `AAEmu.Game/Models/Game/Bots/BotsConfig.cs` | `Bots` config section, added to `AppConfiguration` through its partial class. |
| `AAEmu.Game/Core/Managers/BotManager.cs` | Create, login, logout, summon, roster from the database, keep-alive tick, automatic login after a restart. |
| `AAEmu.Game/Scripts/Commands/BotCmd.cs` | `/bot add <name> [ability]`, `login`, `logout`, `here`, `list`. Admin level (100) by default. |
| `AAEmu.UnitTests/Game/Models/Game/Bots/` | Tests for the session and for packet injection. |

Design choices that differ from the first draft of this plan:

- **No `BotLoginService`.** Bots enter the world by running the existing handlers (`CSSelectCharacterPacket`, `CSSpawnCharacterPacket`, `CSNotifyInGamePacket`, `CSNotifyInGameCompletedPacket`) with a hand-written packet body. No existing file was edited, and bots cannot drift from the player login path. The same `Bot.Send` is the intended way to loot, answer invites and resurrect in later phases.
- **Bot accounts need no Login-server row.** One account per bot, ids from `Bots.AccountIdBase` (1,900,000,000) upwards. The game database row is created on demand and forced to access level 0.
- **The roster is the `characters` table.** Any non-deleted character on an account id at or above the base is a bot. No schema change.
- **Appearance is copied** from the GM who runs `/bot add`, or from the player they have targeted. A preset library comes with phase 5.
- **Keep-alive.** The server drops connections after 30 s without a ping and removes characters after 2 minutes without packets. `BotManager` refreshes both timers every second.

Check these first in a live server:

1. `/bot add Tester` shows a character next to you with the right looks and a nameplate.
2. The visual options sent at spawn (`BotManager.WriteVisualOptions`) are a guess. Compare with what a real client sends if the bot shows no helmet, cloak or costume.
3. `/bot logout Tester`, then `/bot login Tester`. The bot returns where it stood.
4. Restart the server. The bot logs itself in about 20 s after the first tick.
5. Leave it online for 5 minutes to confirm the keep-alive holds.
6. Existing GM commands that teleport a player (`/move <bot> tome`) set `DisabledSetPosition` and wait for a client reply, which freezes a bot. Use `/bot here`. Phase 2 handles teleport packets in the session.

Known cost: every packet sent to a bot is still encoded before `BotSession` drops it. Skipping the encode needs a small edit to `GameConnection.SendPacket` and matters at population scale (phase 5).

Build tooling: this machine had no .NET SDK. SDK 10 is installed for the user in `%USERPROFILE%\.dotnet`. Use that `dotnet.exe`, or add the folder to `PATH`.

### Phase 2 part 1, written 2026-12-21 (untested in game)

Straight-line movement. Paths around obstacles (A*) come next.

| File | Job |
| --- | --- |
| `AAEmu.Game/Models/Game/Bots/BotSteering.cs` | Step and height math, no game state, unit tested |
| `AAEmu.Game/Models/Game/Bots/BotMover.cs` | Per-bot goto and follow, sends `CSMoveUnitPacket` through `Bot.Send` |
| `BotManager.MoveTick` | 100 ms tick that updates every online bot's mover |
| `/bot follow`, `/bot goto`, `/bot stop` | Follow the caller, walk to the caller's position, stand still |

Config under `Bots`: `RunSpeed` (5.4 m/s), `FollowDistance` (3 m), `FollowTeleportDistance` (100 m).

Guesses to check in a client:

1. Run speed 5.4 m/s. If the bot falls behind or outruns a player, change `Bots.RunSpeed`.
2. Velocity is sent as millimeters per second, inferred from the fixed 4000 NPCs send. Wrong scale shows as stutter or a sliding animation.
3. Height comes from `WorldManager.GetHeight`. With no floor data the bot slopes straight to the goal's height, so it can clip hills.
4. A bot standing on a ship, elevator or mount does not move.

### Phase 3 part 1, written 2026-12-21 (untested in game)

Phase 2 part 1 was verified in game on 2026-12-21. A* paths were postponed, bots still walk in straight lines.

| File | Job |
| --- | --- |
| `AAEmu.Game/Models/Game/Bots/BotBrain.cs` | Target choice, auto attack, skill use, revive after death |
| `BotMover.Chase` / `StopChase` | Run to a unit, hold a range, face it. Overrides goto and follow during a fight |
| `BotManager.BrainTick` | 250 ms tick that updates every online bot's brain |
| `BotManager.Teleport` | Server-side move used after a revive |
| `/bot attack`, `/bot grind [on\|off]` | Fight the caller's target, hunt hostile NPCs nearby. `/bot stop` ends both |

Behaviour: a bot always fights back against NPCs that target it. Skills are called on the server (`Skill.Use`), not through `CSStartSkillPacket`, because that handler sleeps 100 ms per call. The rotation is "first learned single-target hostile skill that is ready and in range"; refused skills are skipped for 4 s.

Config under `Bots`: `GrindRadius` (50 m), `GrindMaxLevelAbove` (2), `LeashDistance` (80 m), `ReviveDelaySeconds` (10).

Guesses to check in a client:

1. Basic attack is always skill 2 (melee), also for a bot holding a bow.
2. The bot faces its target with a stop-type movement packet. Skills that need the target in front fail if this is wrong.
3. Revive uses `CSResurrectCharacterPacket` and then teleports to `PortalManager.GetClosestReturnPortal`. In a war zone the handler may announce a different point than the one the bot lands on.
4. A revived grinding bot hunts where it revived. It does not walk back.
5. No looting, no resting at low health, no healing.

### Phase 4 part 1, written 2026-12-21 (untested in game)

Phase 3 part 1 was verified in game on 2026-12-21.

| Where | Job |
| --- | --- |
| `BotBrain.Loot` | 1.5 s after a target dies, takes all its loot through `CSLootOpenBagPacket` (loot all) |
| `BotBrain.UpdateResting` | A grinding bot under 40% health picks no new fights until health and mana are at 80% |
| `BotBrain.LearnSkills` | When the character or a tree levels up, tries to learn every unlocked skill of the bot's trees through `CSLearnSkillPacket` |
| `SkillManager.GetSkillTemplates` | New accessor. First edit to an existing AAEmu file |

Config under `Bots`: `Loot`, `LearnSkills`, `RestBelowPercent` (40), `RestUntilPercent` (80).

Guesses to check in a client:

1. "Learnable" means `NeedLearn && Show` and a real skill tree. This may pick up skills a player could not choose.
2. Skills are learned lowest tree level first, lowest id first. No builds yet.
3. Nothing empties the bags. A full bag stops looting.
4. Still to do in this phase: gear for the bot's level, bag cleanup, passive skills.

### Phase 5 part 1, written 2026-12-21 (untested in game)

Phase 4 part 1 was verified in game on 2026-12-21.

| Where | Job |
| --- | --- |
| `BotNames` | Made-up names, unit tested |
| `BotManager.Populate`, `/bot populate <count> [ability\|random]` | Creates up to 50 bots per command around the caller, random combat tree, queued for login, hunting on arrival |
| `BotManager.Remove`, `/bot remove <name\|all>` | Logs out and marks the character deleted |
| `BotManager.QueueLogin` | Logins are spread out, `Bots.LoginsPerSecond` (2). Startup auto-login uses the same queue |
| `BotSession.DropWithoutEncoding` + `GameConnection.SendPacket` | Packets for bots are no longer encoded. Second edit to an existing AAEmu file |
| `/bot list` | Shows queued logins and the average cost of the movement and decision ticks |

Config under `Bots`: `AutoGrind` (false), `LoginsPerSecond` (2), `SkipPacketEncoding` (true). `MaxBots` is still 50.

Open in this phase:

1. Every bot of one populate call copies one character's race, gender and looks.
2. No zone assignment, bots hunt where they were created.
3. No session lengths, bots stay online.
4. Brains run at full rate with no player nearby. Decide after reading the tick cost at 50 and 200 bots.

### Phase 6 part 1, written 2026-12-21 (untested in game)

Phase 5 part 1 was verified in game on 2026-12-21: 50 bots cost 1.6 ms of the 100 ms movement tick and 1.0 ms of the 250 ms decision tick, so no brain throttling is planned.

| Where | Job |
| --- | --- |
| `BotSession.PacketObserver`, `BotSession.Receive` | The connection hands every outgoing packet object to the bot before dropping it |
| `BotSocial` | Keeps party invites and chat packets in an inbox, handles them on the brain tick |
| `BotSocial.UpdateLeader` | A bot in a party led by a real player follows that leader. Checked once a second |
| `BotSocial.GetAssistTarget` | The leader's target while the leader is in battle. First choice in `BotBrain.FindTarget` |
| `BotChatCommands` | Parses the first word of a chat line, unit tested |

Chat commands, by whisper or party or raid chat, from the party leader only: `follow`/`come`, `stay`/`stop`/`wait`, `attack`/`kill`/`assist`, `grind`/`hunt`, `leave`/`dismiss`/`bye`, `help`. The bot answers by whisper.

Chat packets keep their fields private, so `BotSocial.TryReadChat` writes the packet to a stream and reads it back.

Config under `Bots`: `AcceptPartyInvites` (true), `ChatReplies` (true).

Guesses to check in a client:

1. The invite reply sends zero for the team and owner ids. `TeamManager.ReplyToJoinTeam` looks the invitation up by who answers.
2. Whisper replies fail between hostile factions, the chat handler blocks those.
3. Duel and trade requests are not answered. They are left to time out.
4. A bot is not shown differently in who lists or friend lists. Not looked at yet.

### Phase 7 part 1, written 2026-12-21 (untested in game)

Phase 6 part 1 was verified in game on 2026-12-21.

User decision 2026-12-21 for phase 7: bots should do everything a player would. Quest where possible, otherwise grind, travel and gather. Build order: routes, roaming, gathering, questing. This part is routes and roaming.

| Where | Job |
| --- | --- |
| `BotPathfinder` | A* route on the NPC navigation data (`PathNode.FindPath`, `GeoData.ReducePath`, `Floor.ApplyPathWaypointZ`). Returns null with no data or an unreasonable route |
| `BotMover.NextWaypoint` | Goals further than `PathMinDistance` are walked waypoint by waypoint. Searches again when the goal moves 6 m, at most every 1.5 s. Walks straight for 10 s after a failed search |
| `BotBrain.Roam` | A grinding bot with no target walks to a random point within `RoamRadius` of where it started grinding, after a 4 to 14 s pause. After a revive it walks back to that place |
| `/bot list` | Shows route searches and how many found no route |

Config under `Bots`: `UsePathfinding` (true), `PathMinDistance` (4 m, was 12), `PathSearchesPerTick` (20, was 2), `Roam` (true), `RoamRadius` (60 m).

Nothing on the server blocks a bot that walks through a wall, so a route only changes how the walk looks. There is no stuck detector for the same reason.

Guesses to check in a client:

1. Route quality is unknown. `PathNode.FindPath` gives up after a step limit and returns where it got to; routes more than 2.5 times the straight line plus 20 m are thrown away.
2. Search cost is unknown. Watch the movement tick cost in `/bot list` with 50 bots roaming.
3. A high share of searches without a route means the navigation data is missing for that zone.

### Phase 7 part 2, verified in game 2026-12-21

Gathering and questing for bots that act on their own (`Grind` on). Order of what such a bot does when it is not fighting: finish the node it is gathering, then its quest, then roam its hunting ground. Between fights it may start on a wild node near it.

| Where | Job |
| --- | --- |
| `BotQuestRules` | Reads quest templates only: which quests a bot can do, what an objective asks for, where a quest is handed in. Unit tested |
| `BotQuestCatalog` | Built on first use from the main world: quests per giver NPC, spawn points per NPC template (from the NPC spawners), NPCs per dropped item (from the loot tables). Logs how many quests are usable |
| `BotQuester` | One quest at a time. Finds a giver within `QuestSearchRadius`, walks there, takes the quest (`CSStartQuestContextPacket`), does the objective, hands in (`CSChangeTargetPacket` + `CSCompleteQuestContextPacket`). Drops a quest without progress for `QuestStallMinutes` (`CSDropQuestContextPacket`) and leaves it alone for 2 hours |
| `BotGatherer` | Nearest wild doodad within `GatherRadius` whose current func is a gather type with a skill; walks to it and casts that skill on it. Pause of `GatherPauseSeconds` to twice that between nodes |
| `BotBrain.Act` | Picks between the three. Quest prey is fought before other prey; on the way somewhere for a quest other mobs are left alone unless they attack |
| `QuestManager.GetTemplates` | New accessor, the third edit to an existing AAEmu file |
| `/bot list` | Quests taken, completed, given up, usable; nodes gathered; what each bot is doing |

Supported quests: taken from an NPC, not repeatable, no fail step. Objectives: kill an NPC, kill from a monster group, talk to an NPC, use a doodad, collect an item (from the highlighted doodad, from the quest's own supplies, or from NPCs whose loot table has it). Handed in at an NPC, at a doodad, from the journal, or completing by itself. Everything else is never taken.

Config under `Bots`: `Quest` (true), `QuestSearchRadius` (300 m), `QuestTravelRadius` (1500 m), `QuestMaxLevelsBelow` (8), `QuestStallMinutes` (8), `Gather` (true), `GatherRadius` (40 m), `GatherPauseSeconds` (25), `FreeLabor` (true: a bot out of labor is given 200).

Guesses to check in a client:

1. How many quests the catalog accepts. The log line `Bot quest catalog: N of M quests usable` tells.
2. Doodad use goes through `Skill.Use` with a doodad target and a `SkillObject` of type None. Whether the harvest lands in the bag without a loot window is unknown.
3. The bots know where NPCs spawn but not where doodads are. A doodad objective only works when one is within 120 m.
4. Quest NPCs of the enemy faction are only recognised on arrival.
5. Reward choice is always the first option. Quest rewards are not equipped.
6. A quest that cannot be finished costs a bot up to `QuestStallMinutes` before it is dropped.

### Phase 7 part 3, written 2026-12-21 (untested in game)

In-game result of part 2 (42 bots): 118 quests taken, 79 completed, 0 given up, 1858 quests usable. Two problems reported and fixed here, plus gear and bag upkeep as the next step.

| Where | Change |
| --- | --- |
| `BotPathfinder.Find` | Every search failed (1479 of 1479). The check `ZoneBaiLoader.Count == 0` is true for the main world, which keeps navigation data per map cell. Check removed. Failures are now counted by reason: no data, none found, detour, error |
| `BotMover.NextWaypoint` | A long walk is searched in legs of `PathLegLength` (80 m), because the A* cost grows fast with distance. A leg ends on the navigation point nearest to a point on the straight line |
| `BotSocial` | Duels: reads `SCDuelChallengedPacket`, answers with `CSStartDuelPacket` (0 to accept, 507 to turn down), fights the challenger 3.5 s after accepting. Turns down when fighting, already in a duel, below `DuelMinHealthPercent`, or the challenger is over 30 m away |
| `BotOutfitter` | Every 15 s out of combat: puts on a better item from the bag (`CSSwapItemsPacket`), then throws out the cheapest sellable stacks when fewer than `BagMinFreeSlots` are free (`CSDestroyItemPacket`, at most 10 per pass). Armor only of the type worn in that slot, weapons only of the kind in the main hand. Quest items and unsellable items are kept |

Config under `Bots`: `PathLegLength` (150 m, was 80), `AcceptDuels` (true), `DuelMinHealthPercent` (50), `ManageGear` (true), `CleanBags` (true), `BagMinFreeSlots` (5).

Guesses to check in a client:

1. Route searches now really run. Their cost per search is unknown; watch the movement tick cost.
2. "Nodes gathered" was 0 in the part 2 screenshot although gathering was reported working.
3. Whether a bot's target is dropped cleanly when a duel ends.

### Phase 7 part 4, written 2026-12-21 (untested in game)

Skill rotations. The user asked for data from archeage.fandom.com; the site answers automated reads with HTTP 402, so nothing was taken from it. The table in `BotRotations` was first written from memory, then corrected on 2026-12-21 against the ten skill tree pages of wiki.aa-classic.com, which could be read. That wiki describes a later game version (it lists abyssal skills and skill variants), so names still have to be confirmed by the server's own count of matched names.

| Where | Job |
| --- | --- |
| `BotRotations` | About 115 skills by English name with a use (attack, attack around self, self buff, self heal, never) and a priority |
| `BotBrain.RefreshKit` | Matches the bot's learned skills to the table by `LocalizationManager.Get("skills", "name", id)`. The game data decides how a skill is aimed; a rule that cannot be aimed is dropped. Unlisted plain single-target attacks are still used, last |
| `BotBrain.UseSkill` | Heal below `HealBelowPercent`, then buffs (at most every 25 s each), then attacks by priority. Skills are now also tried before the bot is in melee reach, so charges and ranged skills open the fight |
| `/bot list` and log | `Bot rotations: N of M skill names found in the game data, not found: ...` once, at the first fight |

Config under `Bots`: `UseRotations` (true), `HealBelowPercent` (50). Toggles and channeled skills are still not used.

### Phase 8 part 1, written 2026-12-21 (untested in game)

World population: bots of every playable race, each with its own face, starting where players of that race start. Parts 3 and 4 of phase 7 (route fix, duels, gear, rotations) are still untested as well.

| Where | Job |
| --- | --- |
| `BotLooks` | Faces for bots, borrowed from NPC templates of the playable races (Nuian, Elf, Hariharan, Ferre) that carry a full face. Body parts marked NPC-only are left to the race default. Logs how many faces it found per race and gender |
| `BotManager.Create(name, look, ability, position, ...)` | Creation now takes a look and an optional position; null means the race's starting place from the character template |
| `BotManager.Seed` | `count` bots round robin over the playable races, at each race's starting place spread over 8 m, queued for login and set to act on their own |
| `BotManager.Populate` | With `VaryLooks` (true) each bot gets a random gender and face of the reference character's race instead of being its twin |
| `/bot seed <count> [race or all] [ability or random]` | New command. `/bot populate` no longer has its own limit of 50 per command, only `MaxBots` |

Guesses to check in a client:

1. Whether NPC faces look right on a player character, and how many the data has per race.
2. Whether bots that start in the other faction's zones run into trouble (they are hostile to the GM's faction).
3. Many bots share the same starter quests, so starter mobs may be contested.

### Phase 7 part 5, written 2026-12-21 (untested in game)

Sprint and chat, asked for between phases.

| Where | Job |
| --- | --- |
| `BotBrain.UpdateSprint` | Sprints (the Dash buff, 2675) on walks of `SprintMinDistance` or more, stops near the goal, in a fight, or below `SprintStopManaPercent` mana. The skill is found at run time: by the buff it gives, then by the name Sprint or Dash |
| `BotChatLines` | Every line bots say, with slots for level, zone, quest, mob and player name; classifying a player's line; typing styles per bot (lowercase, capitalized, proper, loud) |
| `BotChatter` | Say near players, conversations in faction chat and zone shout with answers from other bots, answers to players, whisper replies, lines for events (duel accepted, declined, won, lost, draw; party joined and left; close call; kill taunt; level up; quest done; death). Quiet while no player is online |
| `BotKnowledge`, `BotKnowledgeRules` | Answers "where is X", "what drops X" and "who gives X" from spawn points, loot tables and quest templates, with direction and distance from the asker |

### Phase 8 part 2, written 2026-12-21 (untested in game)

A population that runs itself.

| Where | Job |
| --- | --- |
| `BotManager.StartPopulation`, `SeedBacklog` | With `TargetPopulation` the server makes the missing bots after a start, three per second, over the playable races |
| `BotManager.RotateSessions` | With `OnlineTarget` only that many bots are online. Each stays `SessionMinutesMin` to `SessionMinutesMax` minutes, then logs out when it is not fighting or in a player's party, and an offline bot takes its place. A manual `/bot logout` is undone by this while it is on |
| `BotQuester.MoveOn` | A bot with no quest within `QuestSearchRadius` looks up to `QuestMoveOnRadius` (5000 m) for an NPC that is not hostile and has a quest for its level, and travels there. Checked every 90 seconds |
| `/bot info <name>` | Level, race, trees, health, mana, position, activity, target, party leader, walk state, quest, typing style |

Guesses to check in a client:

1. Whether long walks to a new area end somewhere sensible, the route may cross water or enemy land.
2. Whether a bot that logs out and in again carries on where it stopped.

### Phase 8 part 3 and phase 9 part 1, written 2026-12-21 (untested in game)

| Where | Job |
| --- | --- |
| `BotTrader` | Auction house: lists a random sellable item at about four times its merchant value, buys or bids on lots by how the price compares to that value (players' lots first), empties the mailbox, advertises some lots in trade chat |
| `BotRider` | Mounts: on a trip of `MountMinDistance` or more a bot calls its mount with the mount item's skill, gets on (`CSMountMatePacket`), and gets off and despawns it near the goal, in a fight or on death. A bot without a mount item is given one for its race, found by item name (horse, elk, leomorph, snowlion) |
| `BotMover` | While the bot rides, movement packets carry the mount's object id and `MountSpeed`; `PauseUntil` holds the bot still while it calls the mount |
| `BotSocial.DeclineTrade` | A trade request gets a spoken "no", the server has no way to refuse one |

Guesses to check in a client:

1. Whether the mount items are found by name (the `Bot mounts:` log line and `/bot list` show the counts), and whether the item skill calls the mount when cast by a bot.
2. Whether a mounted bot looks right while moving: the bot on the mount, both moving together, no rubber-banding.

### Phase 9 part 2, written 2026-12-21 (untested in game)

| Where | Job |
| --- | --- |
| `BotRotations.EffectiveUse`, `WantsToggleOn` | A listed buff that the game data marks as a toggle (songs) is switched on in a fight with `ToggleStartManaPercent` mana or more, off below `ToggleStopManaPercent` and when the fight ends |
| `BotBrain.RefreshKit`, `EndFightSkills` | Listed channeled skills are used; a channel still running when the target dies is stopped with `CSStopCastingPacket` |
| `BotManager.UpdateNearPlayer`, `ThinksThisPass` | Bots with no player within `IdleDistance` think every `IdleThinkDivider` passes, spread evenly. Bots in a player's party always think at full rate. Movement is not slowed |

Not done on purpose: the who list. `CSSearchListPacket` is not implemented in the emulator, so there is no list for bots to appear in.

### Phase 10 part 1, written 2026-12-21 (untested in game)

| Where | Job |
| --- | --- |
| `BotSocial.AnswerTrade`, `FollowTrade`, `EndTrade` | A bot opens a trade with a player within 12 m when it is not fighting, puts nothing up, locks after the player locks and confirms after the player confirms, says thanks, and closes a window left open for 90 seconds. Otherwise it says no out loud |
| `BotOutfitter.SellJunk` | With a merchant NPC within `MerchantRadius` and the bag filling up, the cheapest sellable stacks go to the merchant (`CSSellItemsPacket`) before anything is destroyed |
| `BotOutfitter.IsJunk`, `BotTrader.CanSell` | The mount item is never sold, listed or thrown out |

### Phase 11, written 2026-12-21 (untested in game)

Came out of a 1000-bot stress test and a read of cmangos playerbots.

| Where | Job |
| --- | --- |
| `ManaRegenManager.Tick`, `AIManager.Tick` | Two lock-order deadlocks in the emulator itself, found from a stack dump: both now copy their list under the lock and work outside it |
| `BotManager.LoopWatch`, `CheckLoops` | Watchdog: logs where a bot loop has been stuck |
| `BotManager.NextActivity`, `Stretch`, `BotsConfig.Load.cs` | Load control: unwatched bots move in coarse steps and think less often as the loops fill up |
| `BotLeveler`, `BotsConfig.Levels.cs` | New bots at a spread of levels with trees, gear and a fitting place |
| `BotFarmer`, `BotFarmerRules` | Planting and harvesting on public farms, labor reserve |
| `BotFlee`, `BotPvp` | Fleeing, kiting, defending against and (optionally) attacking players |
| `BotGlider`, `BotGliderRules` | Glider handed out at login; glides are steps of the mover with the `Gliding` buff |
| `BotPackRunner` | Trade pack runs through `CSSellBackpackGoodsPacket`; uses `BotTraveller` for the walk |
| `BotTravelGraph`, `BotTraveller`, `BotTravelRules` | Map of places from spawn data, trips along it |
| `BotErrands` | Trips to merchant, auctioneer and mailbox; town idling |
| `BotExpeditions*` | Bot expeditions and families, invites, expedition and family chat |
| `BotChatLines.TreeName`, `FormatPrice` | New greeting and zone lines with `{class}`, `{item}` and `{price}` |

Small accessors added to existing managers: `PublicFarmManager.FarmZones`, `SpecialtyManager.GetSpecialtyNpcs` and `GetSpecialtyBundleItem`, `SpawnManager.GetAllDoodadSpawners`, `ExpressTextManager.GetAnimatedExpressIds`.

Left for later: ships and fishing, crafting, boarding carriages and airships, a money budget.

### Server speed with many bots, written 2026-12-23 (on the server since then, monster pass 24 ms on average and 56 ms at worst with 500 bots)

Came out of a monster pass of 957 ms in `/bot info`. The pass is due every 100 ms.

| Where | Change |
| --- | --- |
| `Skill.RunEffects`, `EffectTemplate.WaitAfter`, `PlotTree`, `SpawnDoodad` | Effects that wait, such as speech bubbles, run beside the loop that moves every monster. They used to sleep inside it |
| `World/Navigation/` | New route search over the navigation triangles for monsters and bots: `PointTree`, `NavBlock`, `NavSearch`, `NavMesh`. `World.NavMeshRoutes` off brings the old search back after a restart |
| `BaseCombatBehavior.Chase` | A monster walks straight at its target when the way is free and follows a route when it is not. `World.NpcChaseRouteFixes` off brings the original chase back |
| `Region`, `Buffs`, `NpcSpawner` | Lists that are read far more often than written are replaced on a change, so readers need no lock and no copy. Each spawner has its own lock |
| `Unit.ListenTo`, `StopListeningTo` | A monster that lets go of a target also lets go of its events. The handlers used to pile up for as long as a bot lived |
| `WorldCell`, `WorldTemplate.LoadAhead`, `AAPak`, `ClientSource` | A map square loads in the background before anyone reaches it, faster and with less memory |
| `CharacterManager.GetEffectiveAccessLevel`, `CSChangeTargetPacket`, `Transform` | Bots no longer ask the database when they change target or move |
| `BotLeveler.Arm` | A bot without a weapon is handed one at login. Four skill trees have no starting weapon in the game data |
| `SkillManager.GetNpSkillTemplate` | A monster skill that is missing from the game data is passed over. It used to raise an error when the monster's fight began |
| `PassTimes`, `/bot info server` | Mean and worst pass of the last minute, late passes, slowest monster, map squares, routes and lock waits |

### Speed of the decision loop, written 2026-12-23 (measured offline, untested in game)

Came out of a decision pass of 120 ms on average and 391 ms at worst in `/bot info` with 500 bots. The load control had slowed unwatched bots down to 21% of their pace. In the offline test with 500 bots a pass went from 80 ms to 7 ms in a Debug build.

| Where | Change |
| --- | --- |
| `MateManager.AddActiveMateAndSpawn`, `DelayedMateSpawnTask` | A called pet or mount appears 50 ms later through a task. The call used to sleep that long inside the loop that decides for every bot |
| `BotRider.LeaveAtShore`, `BotMover` | A bot that got off at deep water waits 20 seconds before it calls its mount again. Some got on and off every second and never started to swim |
| `AccountManager`, `PendingAccountValues` | Labor and the divine clock are kept in memory and written every 30 seconds in one transaction, and once more when the server stops. A crash loses up to 30 seconds of them. Credits and loyalty are still written at once |
| `TimedRewardsManager` | Credits and loyalty are not touched when the configured amount is 0 |
| `PortalManager.GetClosestReturnPortal` | The factions of each return point are prepared once. Every revive used to search 1,730 rows for each of 281 points, twice |
| `Unit.Hpp`, `BotBrain.ManaPercent`, `BotFlee`, `BotBrain.UpdateSprint` | Maximum health and mana come from a formula over all gear and buffs. They are read once instead of twice, and only after the cheap conditions |
| `BotManager.UpdateNearPlayer` | Only bots in a party with a player count as watched. Bots that had just each other in their party used to count too |
| `ItemManager`, `MailManager`, `HousingManager` | Lists of containers, mails and houses are safe to read while another thread changes them. An autosave could fail when a bot called its mount at the same moment |
| `Directory.Build.props` | Debug builds are optimized, which halves the time of all loops. `-p:Optimize=false` gives the old kind of build for a debugger |
| `StepTimes`, `/bot info server` | Names the steps that take most of the decision time |

### Rest of the ArcheAge activities, written 2026-12-24 (played by bots offline, untested in game)

| File | What it does |
| --- | --- |
| `BotOuting.cs`, `BotDungeon*.cs`, `BotBoss*.cs`, `BotRift.cs` | Groups of bots for dungeons, world bosses and rifts. |
| `Models/Game/TowerDefs/`, `TowerDefManager.cs`, `Scripts/Commands/TowerDef.cs` | Rifts on the server, for players and bots. |
| `BotTransfers.cs`, `BotPassenger.cs` | Rides on carriages and airships. |
| `BotPackMaker.cs`, `BotCart.cs` | Packs made at the workbench, farm wagons. |
| `BotSeaGrid.cs`, `BotSeaChart.cs`, `BotSailor.cs` | Depth map of the sea, harbors and ways between them, steering a clipper. |
| `BotLake.cs`, `BotAngler.cs` | Sport fishing in lakes. |
| `BotPointShopper.cs`, `BotSongs.cs`, `BotChair.cs` | Honor and badge shops, music with sound, chairs. |

Faults of the emulator that were in the way and are fixed, for players too:

- A big fish on the line froze after it was reeled in on uneven ground, and was pushed away instead of pulled in (`DashSkillController.cs`, `LeapSkillController.cs`). Nobody could land one.
- A buff that ran out in the moment it was refreshed could lock up the server's buffs (`Buff.cs`). The loop of the monsters then stood still until a restart. The watchdog in `BotManager` now watches that loop as well.
- The server ran out of item ids at about 100,000 (`IdManager.cs`), and every looted item used up a second id that was never given back (`LootingContainer.cs`).
- A fish stand paid twice for one fish (`DoodadFuncBuyFish.cs`).
- Monsters, portals and bosses of rifts stood around all the time. With `World.TowerDefEvents` they only come while the rift is open (`NpcSpawner.IsHeldBack`).
- Instances that ended were not cleaned up fully (`WorldInstance.cs`, `Dungeon.cs`, `InstantGame.cs` and the managers they use).

Blocked until the emulator has them: bounties, castles and sieges, the who list.

### More varied chat, written 2026-12-24 (untested in game)

| File | What it does |
| --- | --- |
| `BotChatTopicLines.cs` | What bots talk about besides the game, sorted by subject, with holiday tables that only count around their dates. `ChatOffTopicPercent` decides how often. New lines go here. |
| `BotChatMemory.cs` | Remembers the lines used lately for each table on its own. It used to be the last 40 lines of all tables together. |
| `BotChatLines.cs` | Choices such as `[cat\|dog]` in a line, an even pick among the lines that fit, and answers that have their slots filled. Bots used to say `{mob}` literally in answers. |
| `BotChatter.cs`, `BotExpeditionsKeeper.cs` | Conversations of different length, also out loud near a player and in guild chat. |

### World events in chat, written 2026-12-24 (tried offline on the real server code, untested in game)

| File | What it does |
| --- | --- |
| `BotWorldEventLines.cs` | What bots say about rifts, wars, world bosses and fights between players. `News` goes to the faction, `Here` is shouted in the zone, `Talk` is used at any time and never claims that something is going on. New lines go here. |
| `BotWorldNews.cs` | Looks at the rifts, the state of the zones, the world bosses and who dies in the open world every three seconds, and has a bot of each side that has a player online talk about it. One thing every 25 to 60 seconds, what happens where a player is comes first, and nothing older than two minutes. |
| `BotChatter.cs` | Lines that name a zone work now. The name was looked up in a column that does not exist, so bots never used any of those lines. The same went for the zone in answers to "where is" questions. |

### Battles and joining in, written 2026-12-24 (tried offline on the real server code, untested in game)

| File | What it does |
| --- | --- |
| `BotBattle.cs` | Two raids meet in a contested zone. `BotBattleGrounds` finds the middle of roads between villages on another thread. `BotBattleSide` says whom a fighter goes for and when a raid is beaten. `BotWarRaid` is what the leader does. The rules are in `BotBattleRules`. |
| `BotOuting.cs` | Calls battles, lets both sides go to a rift, takes players along who whisper to a bot of the group, and brings bots home that went far away. |
| `BotTraveller.cs` | A bot that others wait for takes the quickest way. Before, some of them walked for miles because they were in the mood for a carriage. |
| `CharacterCombat.cs`, `ZoneConflict.cs`, `ZoneManager.cs` | Faults of the emulator. Kills between players were only counted once a zone was in conflict, where they are ignored, so no zone ever got there by kills. Every contested zone was put into conflict at the start of the server, a leftover from testing. |

### Tanks, healers and damage dealers, written 2026-12-24 (tried offline on the real server code, untested in game)

| File | What it does |
| --- | --- |
| `BotBuilds.cs` | Which skill trees go together, what a bot learns first and whom a heal goes to. The rules are in `BotBuildRules`. New builds go into its table. |
| `BotRotations.cs`, `BotBrain.cs` | New uses for skills that protect the caster and for long buffs that others can have. Heals have a kind, so the big ones are kept for when they are needed. |
| `BotFlee.cs`, `BotTactics.cs` | A hurt bot in a party goes to its healer. No flight and no dodge leads close to mobs that have not noticed the bot. Whoever a boss pulled in walks out again. |
| `BotParty.cs` | When a tank taunts, when a damage dealer waits for the tank, and parties of bots that ask a tank and a healer first. |
| `BotLeveler.cs`, `BotOutfitter.cs` | Weapons that suit the role. Shields and bows get upgrades now, before only the main hand did. |
| `BuffTemplate.cs`, `Npc.cs`, `BaseCombatBehavior.cs` | Fault of the emulator. Taunts did nothing. A taunted monster now attacks the taunter while the taunt lasts, and most taunts put the taunter at the top of its aggro list. This goes for players as well. |

Eight bots against the level 30 boss Treant Ramun lost with the old version (one run). With this one they won all four runs with potions.

### Savings, pet care, battle food and full loads, written 2026-12-25 (tried offline on the real server code, untested in game)

| File | What it does |
| --- | --- |
| `BotSavings.cs` | What a bot saves for and how much of its money it keeps for that. The rules are in `BotSavingsRules`. |
| `BotProvisions.cs` | Food, potions and scrolls before an outing. They are found in the game data by what they do, no list is kept. |
| `BotPet.cs` | Potions, revival and food for a battle pet. |
| `BotCart.cs`, `BotPackRunner.cs` | The states `Load` and `Unload`. Packs are put on the wagon and taken off with the skills of its slots. |
| `HealPet.cs` | Gap in the emulator. The potion for pets did nothing. It heals and revives them now, for players as well. |

### Server speed, second part, written 2026-12-25 (measured offline, untested in game)

| File | What it does |
| --- | --- |
| `NpcSpawnerMap.cs` | Only spawners within reach of a player are looked at. |
| `WorldCell.cs`, `WorldTemplate.cs`, `BotManager.cs` | A bot that teleports waits up to five seconds until the map there is loaded by another thread. |
| `PlotState.cs`, `PlotTree.cs` | A skill plot sleeps until its next step is due. It used to wake up every 15 ms. |
| `CSStartSkillPacket.cs` | The pause of 100 ms before every skill of a player is the setting `World.SkillStartDelayMs` and is 0 now. |
| `SaveManager.cs`, `ServerLoad.cs` | The log names the slowest parts of a save. Stacks are written to a file when the server itself slows down. |

With 500 bots the pass over the regions takes 18.8 ms in the middle and 25.4 ms on average, before 25.2 and 26.9. The worst step of the bot movement went from 98.6 to 23.6 ms.

## How it fits the existing server

| Finding | Where | Consequence |
| --- | --- | --- |
| Connection wraps an interface | `GameConnection(ISession)` in `Core/Network/Connections/GameConnection.cs`; `ISession` in `AAEmu.Commons/Network/Core/Session.cs` | A bot gets a real `GameConnection` over a `BotSession` that discards bytes. About 68 direct `.Connection` uses in 35 files keep working unchanged. `Unit.SendPacket` is already null-safe. |
| Login is three packet handlers | `CSSelectCharacterPacket`, `CSSpawnCharacterPacket`, `CSNotifyInGamePacket` in `Core/Packets/C2G/` | Bot login replays the same calls in order (load, ObjId, `WorldManager.TryAddCharacter`, `Simulation`, `IsOnline`, `Spawn()`, chat channels, `TeamManager.UpdateAtLogin`, `UpdateGearBonuses`). Move the logic into a shared service. |
| Logout path | `GameConnection.OnDisconnect` and `SaveAndRemoveFromWorld`; `CSLeaveWorldPacket` / `LeaveWorldTask` | Bot removal goes through the same save and leave code. |
| Movement is client-authoritative | `CSMoveUnitPacket` | The server only relays positions. A bot computes its own position each tick and broadcasts `SCOneUnitMovementPacket`. |
| NPCs already path and seat on the floor | `Npc.MoveTowards` (Npc.cs ~1158), `Npc.FindPath` (~1334), `AiGeodataManager`, `NavSurfaceSampler`, `FloorResolver` | The bot mover reuses the A* graph and floor sampling. Long-distance path quality is unverified. |
| Skills are callable from server code | `Skill.Use(BaseUnit caster, SkillCaster, SkillCastTarget, SkillObject, bool bypassGcd, out uint)`; see `CSStartSkillPacket` for how arguments are built | Combat needs no packet emulation. |
| NPC AI is typed to NPCs | `NpcAi.Owner` is `Npc` (`Models/Game/AI/v2/Framework/`) | Bots need their own brain. Copy the behaviour/transition pattern. |
| Regions wake on player presence | `Region.HasPlayerActivity()` (`_playerCount`, counted for any `Character`) | Every bot keeps NPC AI ticking around it. Population has a direct CPU cost. |
| Tick source | `TickManager.Instance.OnTick.Subscribe(fn, interval, useAsync)`; `AIManager` uses 100 ms | `BotManager` subscribes the same way. |
| Character creation | `CharacterManager.Create(GameConnection, name, race, gender, bodyItems, customModel, ability1..3, level)` | Works with a bot connection. Needs an account id and passes name validation. |

## New components

All under `AAEmu.Game/Models/Game/Bots/`, with one manager in `Core/Managers/`. Keep edits to existing files small so pulling upstream fixes stays cheap.

| Component | Job |
| --- | --- |
| `BotSession` | Implements `ISession`. Drops outgoing packets, stores attributes, reports a loopback IP. Optional hook lets the brain observe selected outgoing packets such as party invites. |
| `BotManager` | Owns the roster. Logs bots in and out on a schedule, subscribes to `TickManager`, staggers brain updates across ticks. |
| `BotFactory` | Creates bot accounts and characters through `CharacterManager.Create`, then sets level, skills and gear. |
| `BotLoginService` | Enter-world and leave-world sequence shared with the packet handlers. |
| `BotMover` | Path following, speed, facing, floor height, movement broadcast. |
| `BotBrain` | State machine (Idle, Travel, Combat, Loot, Rest, Dead) driven by triggers and actions. |
| `BotCombat` | Target choice, range keeping, skill rotation per skill tree, cooldown and mana checks. |
| `BotSocial` | Answers party invites, declines trades and duels, canned whisper replies. |
| `Configurations/Bots.json` | Enabled flag, population cap, level range, zones, tick rates. Loaded through `AppConfiguration`. |
| `/bot` command | GM command in `Scripts/Commands/`. add, remove, list, goto, follow, attack, debug. |

## Phases

Effort figures are rough estimates for one developer working part time.

### Phase 0 — Working dev environment (1 to 2 days)

- Follow `.agents/skills/aaemu-setup`. Aspire with Docker, or standalone MySQL 8.
- Download the 1.2 client and server data packages (multi-gigabyte manual downloads).
- Run Login and Game, create a GM character, run the unit tests.

**Done when** you can log in with the 1.2 client and run a GM command.

### Phase 1 — Ghost bot (3 to 5 days)

- Write `BotSession`; check every `ISession` member the game touches, including `Socket` and `Ip`.
- Enter the world by running the real packet handlers through `Bot.Send` (replaces the planned `BotLoginService`, see Progress).
- Reserve an account id range for bots; create game-database rows without going through Login. Verify nothing requires a matching `aaemu_login` row.
- Add `/bot add <name>` and `/bot remove <name>`. Removal goes through the normal save and leave path.
- Audit `.Connection` users for code that assumes a client reply.

**Done when** a bot stands next to you, shows a nameplate, can be targeted and inspected, survives a server restart, and logs out cleanly.

### Phase 2 — Movement (1 to 2 weeks)

- Straight-line mover first: integrate position at the 100 ms tick, set facing, broadcast the movement packet with the right move type and flags (compare with what a real client sends in `CSMoveUnitPacket`).
- Seat the bot on the ground with the floor sampler used by `Npc.MoveTowards`.
- Add A* paths from `AiGeodataManager`, with smoothing and a stuck detector that repaths or teleports a short distance.
- Add `/bot goto` and `/bot follow`.
- Measure how far the nav graph reaches across zone borders.

**Done when** a bot follows you across a starter zone without floating, sinking, sliding or rubber-banding in the client.

### Phase 3 — Combat and death (1 to 2 weeks)

- `BotBrain` state machine and the trigger/action framework.
- Target selection by level and distance, approach to skill range, auto attack, one hand-written rotation for a melee build and one for a ranged build.
- Respect global cooldown, cast time, mana and line of sight by reading `SkillResult`.
- Death handling with the resurrect logic from `CSResurrectCharacterPacket`, then walk back.
- Rest when health or mana is low.

**Done when** one bot grinds same-level mobs for 30 minutes unattended, including at least one death and recovery.

### Phase 4 — Loot and progression (1 week)

- Loot corpses through the logic behind `CSLootOpenBagPacket` and `CSLootItemPacket`.
- Learn skills and spend points on level up from a per-build table.
- Generate level-appropriate gear on a timer or on level up. Empty bags of junk automatically.
- Rotation tables for the remaining skill trees.

**Done when** a level 1 bot reaches level 10 with no GM help and sensible gear.

### Phase 5 — Population (1 week)

- Roster generator: names, races, genders, appearance presets, builds.
- Login scheduler with session lengths and a population cap from `Bots.json`.
- Zone assignment by level and faction, with travel or teleport to the assigned zone.
- Load test at 50, 200 and 500 bots. Record tick time and memory. Stagger brain updates and lower the brain rate for bots with no real player nearby.

**Done when** the server holds the target population with the tick inside budget and real players see a believable spread of bots.

### Phase 6 — Social behaviour (1 week)

- Accept party invites (`TeamManager.AskToJoin` → `ReplyToJoinTeam`), follow the leader, assist the leader's target.
- Decline trades and duels, or accept duels as an option.
- Short whisper replies and party chat commands (follow, stay, attack).
- Correct presence in who lists, friend lists and zone chat membership.

**Done when** you can invite a bot, clear a camp together, and dismiss it.

### Phase 7 — Activities beyond grinding (open ended)

Independent items; pick by what makes the world feel alive.

- Kill and collect quests driven from quest templates.
- Gathering, farming and crafting loops.
- Mounts, then trade pack runs on roads.
- PvP in conflict zones.
- Ships and gliders, which need their own movement work.

### Phase 8 — Hardening (ongoing)

- Unit tests for the session, mover math and brain transitions in `AAEmu.UnitTests`.
- Per-bot debug output through `/bot debug` and a tick time metric.
- Merge upstream `develop` into the branch on a regular schedule to pick up emulator fixes.

## Risks

| Risk | Effect | Response |
| --- | --- | --- |
| Nav data gaps | Bots get stuck or walk through terrain. | Stuck detector, zone allow list, teleport fallback. Check coverage in phase 2 before designing travel. |
| Threading | Packet handlers and async ticks touch the same objects. Bot actions add a new caller. | Run all actions for one bot from a single tick callback. Review locking in the code paths bots call. |
| Region wake-up cost | CPU grows with bot spread. | Cluster bots, cap population, slow brains far from real players. |
| Incomplete emulator systems | Bots trigger server bugs players seldom reach. | Keep bots on well-tested systems first. Fix bugs locally as they appear. |
| Client-waits-for-reply flows | Invites, trades and loot rolls hang. | `BotSession` packet hook plus timeouts. |
| Upstream churn | Merge conflicts when pulling fixes from a fast-moving repo. | New code in its own folder, minimal edits elsewhere, frequent merges. |

## Decisions to make

1. Target population. Tens and hundreds of bots lead to different scheduling and performance work.
2. Persistent or disposable bots. The plan assumes persistent characters in the game database that level over time.
3. Marking. Whether players can tell a bot from a person (title, name tag).
4. First activity after grinding. Sets the order inside phase 7.
5. Where the work is backed up. The branch exists only on this machine until a private remote is added.

Decided 2026-12-21: the project stays local, with no upstream contribution planned.
