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

## Progression and gear

- Loot what they kill (verified).
- Put on better armor and weapons from their bag (untested).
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

## Population

- `/bot add`, `/bot populate` and `/bot remove` (verified).
- `/bot seed`: bots of every playable race at their starting places, each with its own face (untested).
- Target population that the server fills by itself after a start (untested).
- Online limit with rotating sessions, so different bots are on over a day (untested).

## Admin tools

- `/bot list`: every bot, plus counters for routes, quests, gathering, gear, skills, sprints, chat, questions, auctions, mounts, population and tick cost.
- `/bot info <name>`: everything about one bot.
- `/bot login`, `logout`, `here`, `follow`, `goto`, `stop`, `attack`, `grind`.
- About 70 settings in the `Bots` config section to turn each feature on or off and tune it.

## Not built yet

- Gliders and ships.
- Trade pack runs.
- Crafting and farming.
- Bots offering items or money in a trade (they only receive).
- Showing up in the who list (the emulator has no who list yet).
