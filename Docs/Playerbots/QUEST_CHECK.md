# Quest check

Made on 2026-12-26 from the game data and the spawn files in this branch. It looks at every quest with an English name (4,740) and asks whether the quest giver, the target, the object, a source for the item and the NPC or object to report to exist in the world.

It does not play the quests, so a quest that is not listed can still have other faults. NPCs and items that only a skill or an event creates count as present.

| Result | Quests |
| --- | --- |
| Can be taken but not finished | 35 |
| Cannot be taken, mostly zones that were never released | 140 |
| NPC walks missing | 14 |

## Can be taken but not finished

The quests that block the most later quests come first.

| Quest | Level | Name | Later quests that need it | Problem |
| --- | --- | --- | --- | --- |
| 6368 | 52 | Stena's Spellbook | 6 | cannot be finished, missing item 34051 Stena's Spellbook only comes from NPC 14859 Stena's Bookshelf, not placed |
| 6369 | 52 | Gildaron's Heart | 5 | cannot be finished, missing item 34052 Gildaron's Heart only comes from NPC 14860 Gildaron the Disobedient, not placed |
| 6048 | 1 | Prologue 12 | 3 | cannot be finished, missing monster group 568 (NPCs 14606, 14607, 14608) |
| 6497 | 50 | Forgotten Letter | 3 | cannot be finished, missing nothing gives item 34526 Forgotten One's Letter |
| 2144 | 1 | Webbed Up | 2 | cannot be finished, missing item 16234 Cobweb only comes from object, not placed |
| 4285 | 33 | The Ghost of Prince Hieronimus | 2 | cannot be finished, missing NPC 8962 Prince Hieronimus |
| 1404 | 0 | Avoid the Gaze | 1 | cannot be finished, missing monster group 76 (NPCs 2269, 2270, 2271); cannot be handed in, missing NPC 5811 Daniela |
| 4568 | 25 | Small Root Pigment Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 4569 | 25 | Small Root Pigment Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 4572 | 25 | Small Seed Oil Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 4573 | 25 | Small Seed Oil Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 4576 | 25 | Opaque Polish Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 4577 | 25 | Opaque Polish Ingredients | 1 | cannot be finished, missing nothing gives item 32103 Charcoal Stabilizer |
| 5557 | 3 | Troublesome Collecting Machine | 0 | cannot be finished, missing NPC 4829 Scrap Collector |
| 5576 | 7 | Wilderness Ambush Lizard | 0 | cannot be finished, missing NPC 4835 Hardscale Lizard |
| 2081 | 8 | Search for company. | 0 | cannot be handed in, missing NPC 7458 Domreo |
| 1043 | 9 | Astra Relic | 0 | cannot be handed in, missing NPC 4629 Detective Lucas |
| 5623 | 12 | Skin a Flea | 0 | cannot be finished, missing NPC 4861 Rowdy Scrapper |
| 5638 | 14 | Be Aware! | 0 | cannot be finished, missing NPC 4865 Hungry Plunderer |
| 5677 | 14 | Precautions | 0 | cannot be handed in, missing NPC 5824 Inspector |
| 1710 | 22 | Kill the Imposter Sage | 0 | cannot be finished, missing NPC 5974 Halton Vimehart the Sage of Strength |
| 1712 | 22 | Detained Allies | 0 | cannot be finished, missing NPC 5960 Arrent |
| 5085 | 33 | A Desperate Soul | 0 | cannot be finished, missing NPC 8962 Prince Hieronimus |
| 3241 | 40 | Bloodhand Shirt | 0 | cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic |
| 3253 | 40 | Bloodhand Pants | 0 | cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic |
| 5945 | 41 | Proof of Service | 0 | cannot be finished, missing item 29946 Proven Veteran Token only comes from object, not placed |
| 2895 | 50 | Song of the Sword | 0 | cannot be finished, missing nothing gives item 18448  |
| 5547 | 50 | Trouble for Traders | 0 | cannot be finished, missing nothing gives item 13711 Scroll: Growling Yawl |
| 5823 | 50 | [Monday] Kill the Reanimated Men | 0 | cannot be finished, missing monster group 539 (NPCs 13869, 13879, 13880, 13881) |
| 5833 | 50 | [Wednesday] Kill the Shackled Priestess | 0 | cannot be finished, missing NPC 13889 Shackled Priestess |
| 5838 | 50 | [Thursday] Kill Non-humans | 0 | cannot be finished, missing monster group 541 (NPCs 13890, 13891, 13892, 13893) |
| 5843 | 50 | [Friday] Kill the Eagle's Half Children | 0 | cannot be finished, missing monster group 542 (NPCs 13895, 13896, 13897) |
| 6066 | 50 | Serpentine Investigation | 0 | cannot be handed in, missing NPC 14413 Jehsen |
| 6449 | 50 | Daru Secret Mission | 0 | cannot be finished, missing NPC 8962 Prince Hieronimus |
| 6455 | 50 | Daru Secret Mission | 0 | cannot be finished, missing NPC 12976 Carmila |

## Cannot be taken

Players never see these. Only worth work if somebody wants to bring the zone back.

| Quest | Level | Name | Later quests that need it | Problem |
| --- | --- | --- | --- | --- |
| 5980 | 0 | 메인스토리_dummy_start | 59 | cannot be taken, missing NPC 14147 Sephvell; cannot be handed in, missing NPC 13873 Toby |
| 6039 | 1 | A Journey Begins | 15 | cannot be taken, missing NPC 14317 Captain |
| 3301 | 40 | Flame Watcher Winters | 13 | cannot be taken, missing NPC 9177; cannot be handed in, missing NPC 9177 |
| 6041 | 1 | The Duty of Nuians | 10 | cannot be taken, missing NPC 14317 Captain |
| 6054 | 1 | The Duty of Elves | 10 | cannot be taken, missing NPC 14317 Captain |
| 6055 | 1 | The Duty of Harani | 10 | cannot be taken, missing NPC 14317 Captain |
| 6056 | 1 | The Duty of Firran | 10 | cannot be taken, missing NPC 14317 Captain |
| 6043 | 1 | Outlaw of the Sea | 9 | cannot be taken, missing NPC 14317 Captain |
| 994 | 5 | Astra Corpse | 9 | cannot be taken, missing NPC 7477 Scout Shaul |
| 1014 | 5 | Defuse the Bomb | 8 | cannot be taken, missing NPC 7477 Scout Shaul |
| 6044 | 1 | Espionage | 7 | cannot be taken, missing NPC 14317 Captain; cannot be handed in, missing NPC 14317 Captain |
| 1936 | 4 | Riding the Cliff Winds | 7 | cannot be taken, missing NPC 7687 Sturm; cannot be handed in, missing NPC 4763 Guard Captain Lamin |
| 6367 | 52 | Bound | 7 | cannot be taken, missing NPC 14749 Slevin |
| 1937 | 3 | Letter to Andelph | 6 | cannot be taken, missing NPC 4763 Guard Captain Lamin; cannot be handed in, missing NPC 5499 Student of Iron Maisky |
| 6046 | 1 | To Glory | 5 | cannot be taken, missing NPC 14317 Captain |
| 1939 | 5 | To the Archeum Refinery | 5 | cannot be taken, missing NPC 5499 Student of Iron Maisky; cannot be handed in, missing NPC 4765 Student of Seeds Lundis |
| 5968 | 50 | A Tracker's Offer | 5 | cannot be taken, missing NPC 14088 Seamist Researcher Chunia; cannot be handed in, missing NPC 13987 Danak |
| 1932 | 2 | Before You Go to the Mine | 4 | cannot be taken, missing NPC 7476 Freibuck; cannot be handed in, missing NPC 4734 Rauf |
| 1940 | 6 | Gems Made from Archeum | 4 | cannot be taken, missing NPC 4765 Student of Seeds Lundis; cannot be handed in, missing NPC 4764 Gold Wolfrel's Student |
| 1010 | 7 | Watcher Schneider's Concern | 4 | cannot be taken, missing NPC 4595 Sunayer; cannot be handed in, missing NPC 4595 Sunayer |
| 5872 | 50 | Fishing Cove: Sturgeon | 4 | cannot be taken, missing NPC 13987 Danak |
| 1929 | 1 | Stranger to Airain Rock_new Dwarven beginning quest | 3 | cannot be taken, missing NPC 4751 Julian; cannot be handed in, missing NPC 4756 Amalia |
| 991 | 3 | Put Up Torches | 3 | cannot be taken, missing NPC 4577 Kline; cannot be handed in, missing NPC 4758 Mine Researcher Tubbin |
| 1000 | 5 | Find the Young Reindeer Dwarf | 3 | cannot be taken, missing NPC 4586 Wulbeck; cannot be handed in, missing NPC 4580 Mirkell |
| 1011 | 7 | Planting Trees | 3 | cannot be taken, missing NPC 4595 Sunayer; cannot be handed in, missing NPC 4595 Sunayer |
| 1036 | 8 | War with the Orcs | 3 | cannot be taken, missing NPC 4748 Frank; cannot be finished, missing NPC 4621 Icefang Orc Warrior / NPC 4625 Icefang Orc Explorer; cannot be handed in, missing NPC 4748 Frank |
| 5873 | 50 | Fishing Cove: Sailfish | 3 | cannot be taken, missing NPC 13987 Danak |
| 6433 | 53 | A Speedy Recovery | 3 | cannot be taken, missing NPC 14861 Slevin; cannot be handed in, missing NPC 14861 Slevin |
| 1930 | 2 | Hot Tea Hits the Spot in the Cold | 2 | cannot be taken, missing NPC 4756 Amalia; cannot be handed in, missing NPC 4756 Amalia |
| 1933 | 2 | Growing Minerals | 2 | cannot be taken, missing NPC 4758 Mine Researcher Tubbin; cannot be handed in, missing NPC 4757 Mine Overseer Leopold |
| 1007 | 7 | Schneider's Message | 2 | cannot be taken, missing NPC 4595 Sunayer; cannot be handed in, missing NPC 4601 Mertier |
| 1023 | 8 | Icicles Work Best For Beer | 2 | cannot be taken, missing NPC 4610 Pete; cannot be handed in, missing NPC 4610 Pete |
| 1038 | 9 | Delivering Medicine | 2 | cannot be taken, missing NPC 4623 Herbalist Nicholas; cannot be handed in, missing NPC 4624 Healer Laura |
| 5196 | 50 | Ardent Arborist | 2 | cannot be taken, missing NPC 12917 Auroria Archeologist |
| 5874 | 50 | Fishing Cove: Bluefin Tuna | 2 | cannot be taken, missing NPC 13987 Danak |
| 6434 | 53 | The Ghostly Mage | 2 | cannot be taken, missing NPC 14861 Slevin |
| 995 | 1 | Stranger to Airain Rock | 1 | cannot be taken, missing NPC 4579 Falluhan; cannot be handed in, missing NPC 4580 Mirkell |
| 1927 | 2 | Tea and Sympathy | 1 | cannot be taken, missing NPC 4756 Amalia; cannot be handed in, missing NPC 4752 Hildebrandt |
| 1934 | 3 | Astra's weapon | 1 | cannot be taken, missing NPC 4757 Mine Overseer Leopold; cannot be finished, missing item 15879 Astra Dagger only comes from NPC 4759 Astra, not placed; cannot be handed in, missing NPC 4757 Mine Overseer Leopold |
| 5558 | 3 | Salvageable? | 1 | cannot be taken, missing NPC 4872 Karan; cannot be handed in, missing NPC 4872 Karan |
| 5561 | 4 | Dirt in Your Eyes! | 1 | cannot be taken, missing NPC 4875 Ifan; cannot be finished, missing NPC 4830 Searbone Elemental; cannot be handed in, missing NPC 4875 Ifan |
| 5564 | 5 | Softening the Stone | 1 | cannot be taken, missing NPC 4876 Tamoor; cannot be handed in, missing NPC 4876 Tamoor |
| 2070 | 6 | A Mounted Reindeer Head | 1 | cannot be taken, missing NPC 4580 Mirkell; cannot be handed in, missing NPC 4588 Veltain |
| 5569 | 6 | Need Firewood | 1 | cannot be taken, missing NPC 4879 Rorik; cannot be finished, missing item 29191 Lifeless Firewood only comes from NPC 4833 Animated Kindling, not placed / nothing gives item 29192 Suitable Firewood; cannot be handed in, missing NPC 4879 Rorik |
| 1012 | 7 | Echo of the Astra Cave | 1 | cannot be taken, missing NPC 4594 Sweper; cannot be handed in, missing NPC 4597 Astra Soul |
| 1016 | 8 | Mertier's Trouble | 1 | cannot be taken, missing NPC 4601 Mertier; cannot be handed in, missing NPC 4603 Miruni |
| 1022 | 8 | Get Sun Herbs | 1 | cannot be taken, missing NPC 4610 Pete; cannot be handed in, missing NPC 4779 Ignita |
| 1024 | 8 | Investigave Coldwind Cave | 1 | cannot be taken, missing NPC 4606 Richter; cannot be handed in, missing NPC 4608 Mistral Elemental |
| 1963 | 8 | Falluhan Remembers | 1 | cannot be taken, missing NPC 4613 Falluhan; cannot be handed in, missing NPC 4619 Search Captain Mayar |
| 1028 | 9 | Stolen Children | 1 | cannot be taken, missing NPC 4611 Conrad; cannot be handed in, missing NPC 7459 Barnaby |
| 1039 | 9 | Protect the Reindeer | 1 | cannot be taken, missing NPC 4624 Healer Laura; cannot be finished, missing NPC 4729 Injured Reindeer; cannot be handed in, missing NPC 4624 Healer Laura |
| 2059 | 10 | Silver Boat | 1 | cannot be taken, missing NPC 4629 Detective Lucas; cannot be handed in, missing NPC 4629 Detective Lucas |
| 5875 | 50 | Fishing Cove: Marlin | 1 | cannot be taken, missing NPC 13987 Danak |
| 1402 | 0 | The Golem That Wants To Be a Giant | 0 | cannot be taken, missing NPC 5809 Bowman Carfass; cannot be handed in, missing NPC 5809 Bowman Carfass |
| 5698 | 0 | Retrieve the Dragon Egg! | 0 | cannot be taken, missing NPC 31 Gama; cannot be handed in, missing NPC 31 Gama |
| 5699 | 0 | Destroy the Dragon Egg! | 0 | cannot be taken, missing NPC 30 Skullshatter; cannot be handed in, missing NPC 30 Skullshatter |
| 4660 | 1 | Treasure Hunt | 0 | cannot be taken, missing NPC 11934 Treasure Hunting Guide; cannot be handed in, missing NPC 11934 Treasure Hunting Guide |
| 5555 | 1 | Novice Awakes | 0 | cannot be taken, missing NPC 4870 Megran; cannot be handed in, missing NPC 4871 Jesef |
| 988 | 1 | Kill the Winter Wolves | 0 | cannot be taken, missing NPC 4752 Hildebrandt; cannot be finished, missing NPC 4574 Winter Mountain Goat; cannot be handed in, missing NPC 4752 Hildebrandt |
| 992 | 1 | Logged Wood | 0 | cannot be taken, missing NPC 4573 Starshower Mayor Hoffman; cannot be handed in, missing NPC 4578 Felix |
| 5556 | 2 | Sorry, Boar | 0 | cannot be taken, missing NPC 4871 Jesef; cannot be finished, missing item 29150 Wild Boar Meat only comes from NPC 4827 Red Boar, NPC 4828 Wild Red Boar, not placed; cannot be handed in, missing NPC 4871 Jesef |
| 990 | 2 | Collect Stone | 0 | cannot be taken, missing NPC 4578 Felix; cannot be handed in, missing NPC 4576 Bauer |
| 1935 | 4 | Track Down the Astra | 0 | cannot be taken, missing NPC 4757 Mine Overseer Leopold; cannot be handed in, missing NPC 7477 Scout Shaul |
| 1938 | 4 | Help Pitch the Tent | 0 | cannot be taken, missing NPC 4825 Guard Leon; cannot be handed in, missing NPC 4825 Guard Leon |
| 5559 | 4 | Good Job, Friend | 0 | cannot be taken, missing NPC 4872 Karan; cannot be handed in, missing NPC 4873 Mollo |
| 5560 | 4 | Kill the Dust | 0 | cannot be taken, missing NPC 4874 Amola |
| 5562 | 4 | Your Device | 0 | cannot be taken, missing NPC 4873 Mollo; cannot be handed in, missing NPC 4873 Mollo |
| 5563 | 5 | News of Rolling Stone | 0 | cannot be taken, missing NPC 4875 Ifan; cannot be handed in, missing NPC 4876 Tamoor |
| 5565 | 5 | Hardening the Rock | 0 | cannot be taken, missing NPC 4877 Griff |
| 1001 | 6 | Young Veltain's Sadness | 0 | cannot be taken, missing NPC 4588 Veltain; cannot be handed in, missing NPC 4589 Charlotte |
| 1006 | 6 | Fresh Fruit | 0 | cannot be taken, missing NPC 7502 Hurlock; cannot be handed in, missing NPC 7393 Provisions Officer Patrick |
| 2071 | 6 | Bountiful Couple in Hell | 0 | cannot be taken, missing NPC 4589 Charlotte; cannot be handed in, missing NPC 4588 Veltain |
| 2076 | 6 | Looking Faintly In the Mirror | 0 | cannot be taken, missing NPC 4580 Mirkell; cannot be handed in, missing NPC 4579 Falluhan |
| 2101 | 6 | Stop the Seed Mine Riot | 0 | cannot be taken, missing NPC 4596 Yeti / NPC 4731 Golden Eagle / NPC 4598 Astra Wraith; cannot be finished, missing monster group 122 (NPCs 4596, 4598, 4731) |
| 2102 | 6 | Peace to Coldwind Cave | 0 | cannot be taken, missing NPC 4609 Frenzied Mistral Elemental; cannot be finished, missing NPC 4609 Frenzied Mistral Elemental |
| 2103 | 6 | Kill the Doodlings in the Beer Storehouse | 0 | cannot be taken, missing NPC 4631 Groundling Explorer / NPC 4632 Groundling Shaman / NPC 4633 Groundling Warrior; cannot be finished, missing monster group 124 (NPCs 4631, 4632, 4633) |
| 5566 | 6 | Time to Meet a Friend | 0 | cannot be taken, missing NPC 4878 Harsen |
| 5568 | 6 | Welcome to Youth Village | 0 | cannot be taken, missing NPC 4876 Tamoor; cannot be handed in, missing NPC 4879 Rorik |
| 1005 | 7 | Drinking is Tiring | 0 | cannot be taken, missing NPC 4779 Ignita; cannot be finished, missing NPC 4592 Drunk Patron; cannot be handed in, missing NPC 4779 Ignita |
| 1013 | 7 | Purify Wraith | 0 | cannot be taken, missing NPC 4597 Astra Soul; cannot be handed in, missing NPC 4597 Astra Soul |
| 1030 | 7 | Harvesting Barley | 0 | cannot be taken, missing NPC 4614 Franz; cannot be handed in, missing NPC 4614 Franz |
| 1431 | 7 | We're Short-Handed | 0 | cannot be taken, missing NPC 4636 Rommell; cannot be handed in, missing NPC 4636 Rommell |
| 2104 | 7 | Barley Scrumpers | 0 | cannot be taken, missing NPC 4727 Snow Hare / NPC 4615 Jackdaw; cannot be finished, missing monster group 125 (NPCs 4615, 4727) |
| 5571 | 7 | Toward Burning Energy | 0 | cannot be taken, missing NPC 4879 Rorik; cannot be handed in, missing NPC 4880 Luperon |
| 1017 | 8 | Schroeder's Will | 0 | cannot be taken, missing NPC 4602 Beer Quartermaster Schroeder; cannot be handed in, missing NPC 4602 Beer Quartermaster Schroeder |
| 1018 | 8 | Mirri's Trouble | 0 | cannot be taken, missing NPC 4603 Miruni; cannot be handed in, missing NPC 4603 Miruni |
| 1025 | 8 | Calm the Spirits in Coldwind Cave | 0 | cannot be taken, missing NPC 4608 Mistral Elemental; cannot be handed in, missing NPC 4608 Mistral Elemental |
| 1026 | 8 | Terms of Love | 0 | cannot be taken, missing NPC 4607 Rilla; cannot be handed in, missing NPC 4607 Rilla |
| 1031 | 8 | A Barley Field Filled With Crows | 0 | cannot be taken, missing NPC 7388 Anelle; cannot be finished, missing NPC 4615 Jackdaw; cannot be handed in, missing NPC 7388 Anelle |
| 2098 | 8 | Defeat the Vicious Reindeer Herd | 0 | cannot be taken, missing NPC 4728 Reindeer / NPC 4729 Injured Reindeer; cannot be finished, missing monster group 119 (NPCs 4728, 4729) |
| 1027 | 9 | Beer Thieves | 0 | cannot be taken, missing NPC 4601 Mertier; cannot be finished, missing NPC 4631 Groundling Explorer / NPC 4632 Groundling Shaman / NPC 4633 Groundling Warrior; cannot be handed in, missing NPC 7688 Jager |
| 1033 | 9 | Memory and Iron Golems | 0 | cannot be taken, missing NPC 4795 Reindeer Dwarf Leader Herrington; cannot be finished, missing NPC 4617 Jurihan; cannot be handed in, missing NPC 4618 Kravia |
| 1037 | 9 | Defeat the Orc Chief | 0 | cannot be taken, missing NPC 4635 Mersucci; cannot be finished, missing item 15898 Rottensun's Knife only comes from NPC 4622 Orc Chief Rottensun, not placed; cannot be handed in, missing NPC 4635 Mersucci |
| 1041 | 9 | Burying Dead Reindeer | 0 | cannot be taken, missing NPC 7387 Shakilli; cannot be handed in, missing NPC 7387 Shakilli |
| 1298 | 9 | Reindeer Dwarves and Meteors | 0 | cannot be taken, missing NPC 7462 Sontak; cannot be handed in, missing NPC 7462 Sontak |
| 2074 | 9 | Nymph's Trick | 0 | cannot be taken, missing NPC 7459 Barnaby; cannot be finished, missing NPC 7388 Anelle; cannot be handed in, missing NPC 7501 Mysterious Barnaby |
| 2100 | 9 | Kill the Icefang orc tribe | 0 | cannot be taken, missing NPC 4625 Icefang Orc Explorer / NPC 4621 Icefang Orc Warrior / NPC 4730 Icefang Ogre Warrior; cannot be finished, missing monster group 121 (NPCs 4621, 4625, 4730) |
| 2512 | 9 | Giant Slayer | 0 | cannot be taken, missing NPC 526 Stone Giant; cannot be finished, missing NPC 526 Stone Giant |
| 997 | 9 | Bring Back the Missing Shaman | 0 | cannot be taken, missing NPC 4619 Search Captain Mayar; cannot be handed in, missing NPC 4619 Search Captain Mayar |
| 1042 | 10 | Bomb in the Ice | 0 | cannot be taken, missing NPC 4629 Detective Lucas; cannot be handed in, missing NPC 4629 Detective Lucas |
| 2055 | 10 | To the Iron Door | 0 | cannot be taken, missing NPC 4618 Kravia; cannot be handed in, missing NPC 7461 Glonia |
| 2099 | 10 | Winter Predators | 0 | cannot be taken, missing NPC 4626 White Bear / NPC 4628 Starving Golden Eagle; cannot be finished, missing monster group 120 (NPCs 4626, 4628) |
| 2105 | 10 | Defeat the Enraged Iron Golems | 0 | cannot be taken, missing NPC 4732 Broken Iron Golem; cannot be finished, missing monster group 126 (NPCs 4732) |
| 1941 | 11 | Defeat the Lion Pride Threatening Chaser's Field | 0 | cannot be taken, missing NPC 4829 Scrap Collector / NPC 4830 Searbone Elemental; cannot be finished, missing monster group 96 (NPCs 4829, 4830) |
| 1942 | 11 | Defeat the Harpies Bothering the Ferre | 0 | cannot be taken, missing NPC 4831 Stone Elemental / NPC 4858 Flighty Mechanical Bird; cannot be finished, missing monster group 97 (NPCs 4831, 4858) |
| 1943 | 12 | Defeat the Voracious Boars | 0 | cannot be taken, missing NPC 4827 Red Boar / NPC 4887 Waka; cannot be finished, missing monster group 100 (NPCs 4827, 4887) |
| 1945 | 12 | Defeat the Biarms Harassing the Researchers | 0 | cannot be taken, missing NPC 4834 Bloodshot Doomgaze / NPC 4835 Hardscale Lizard / NPC 4836 Scoundrel / NPC 4884 Morah; cannot be finished, missing monster group 102 (NPCs 4834, 4835, 4836, 4884) |
| 1947 | 12 | Defeat the Enraged Warborn | 0 | cannot be taken, missing NPC 4843 Agitated Miner; cannot be finished, missing NPC 4843 Agitated Miner |
| 1405 | 13 | Whispering Machine | 0 | cannot be taken, missing NPC 5811 Daniela |
| 1398 | 14 | Cleaning the Gorgon Cave | 0 | cannot be taken, missing NPC 5823 Andelph Soldier; cannot be handed in, missing NPC 5823 Andelph Soldier |
| 1399 | 14 | Order to Withdraw | 0 | cannot be taken, missing NPC 5824 Inspector; cannot be handed in, missing NPC 5809 Bowman Carfass |
| 5713 | 14 | Expedition Advance | 0 | cannot be taken, missing NPC 5824 Inspector; cannot be handed in, missing NPC 5824 Inspector |
| 1720 | 20 | Slacking Miners | 0 | cannot be taken, missing NPC 2200 Max the Slacker; cannot be finished, missing NPC 2200 Max the Slacker |
| 5272 | 20 | Carry Mahadevi Trader’s Backpack | 0 | cannot be taken, missing NPC 13010 Mahadevi Clan Master |
| 5134 | 30 | Blue Salt Bandit | 0 | cannot be taken, missing NPC 12697 Reaver Wood; cannot be handed in, missing NPC 12697 Reaver Wood |
| 3244 | 40 | Bloodhand Sleeves | 0 | cannot be taken, missing NPC 9183; cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic; cannot be handed in, missing NPC 9183 |
| 3247 | 40 | Bloodhand Gloves | 0 | cannot be taken, missing NPC 9181; cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic; cannot be handed in, missing NPC 9181 |
| 3250 | 40 | Bloodhand Sash | 0 | cannot be taken, missing NPC 9184; cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic; cannot be handed in, missing NPC 9184 |
| 3256 | 40 | Bloodhand Shoes | 0 | cannot be taken, missing NPC 9182; cannot be finished, missing nothing gives item 19505 Corrupted Soul Relic; cannot be handed in, missing NPC 9182 |
| 6571 | 41 | Bleeding Mistmerrow | 0 | cannot be taken, missing NPC 14866 Windwhip Inspector; cannot be handed in, missing NPC 14871 Windwhip Record Keeper |
| 6572 | 41 | Tahyang’s Wedge | 0 | cannot be taken, missing NPC 14879 Windwhip Recruiter; cannot be handed in, missing NPC 14872 Windwhip Victory Delegate |
| 3322 | 50 | Let's Go to the Beach with Swimsuits! | 0 | cannot be taken, missing NPC 9324 Closing Party Helper; cannot be handed in, missing NPC 9324 Closing Party Helper |
| 5199 | 50 | The Element of Wood | 0 | cannot be taken, missing NPC 12918 Wise Wood Elemental Companion; cannot be handed in, missing NPC 12918 Wise Wood Elemental Companion |
| 5200 | 50 | Not Quite a Green Giant | 0 | cannot be taken, missing NPC 12919 Wise Companion Pepi; cannot be handed in, missing NPC 12919 Wise Companion Pepi |
| 5263 | 50 | Congrats! 100 Days! | 0 | cannot be taken, missing NPC 13078 Hundred Day Delegate; cannot be handed in, missing NPC 13078 Hundred Day Delegate |
| 5298 | 50 | Hundredth Day Feast | 0 | cannot be taken, missing NPC 13077 Hundred Day Delegate; cannot be handed in, missing NPC 13077 Hundred Day Delegate |
| 5685 | 50 | [TEST] AA포인트 테스트 | 0 | cannot be taken, missing NPC 13632 ; cannot be handed in, missing NPC 13632  |
| 5891 | 50 | Golden Ruins: Ravine of Omens Phase 1 | 0 | cannot be taken, missing NPC 14080 Golden Ruins High Priest |
| 5892 | 50 | Golden Ruins: Ravine of Omens Phase 2 | 0 | cannot be taken, missing NPC 14080 Golden Ruins High Priest |
| 5893 | 50 | Golden Ruins: Ravine of Omens Phase 3 | 0 | cannot be taken, missing NPC 14080 Golden Ruins High Priest |
| 5894 | 50 | Monday: Graverobbers of Ruins | 0 | cannot be taken, missing NPC 14162 General Pompeius; cannot be finished, missing monster group 552 (NPCs 14154, 14161); cannot be handed in, missing NPC 14162 General Pompeius |
| 5895 | 50 | Monday: Ruin Guard Golem | 0 | cannot be taken, missing NPC 14163 High Priest Frigia; cannot be handed in, missing NPC 14163 High Priest Frigia |
| 5896 | 50 | Monday: Rebuilding the Kingdom | 0 | cannot be taken, missing NPC 14164 Architect Ankara; cannot be handed in, missing NPC 14164 Architect Ankara |
| 5897 | 50 | Tuesday: Strange Plants of the Ruins | 0 | cannot be taken, missing NPC 14202 High Priest Frigia; cannot be handed in, missing NPC 14202 High Priest Frigia |
| 5898 | 50 | Tuesday: Mysterious Eye | 0 | cannot be taken, missing NPC 14200 General Pompeius; cannot be handed in, missing NPC 14200 General Pompeius |
| 5899 | 50 | Tuesday: Rebuilding the Kingdom | 0 | cannot be taken, missing NPC 14203 Architect Ankara; cannot be handed in, missing NPC 14203 Architect Ankara |
| 5903 | 50 | Wednesday: Investigate the Strange Plants of the Ruins | 0 | cannot be taken, missing NPC 14217 General Pompeius; cannot be handed in, missing NPC 14217 General Pompeius |
| 5918 | 50 | Defeat the Epherium Vanguard | 0 | cannot be taken, missing NPC 13812 Kazar; cannot be handed in, missing NPC 13812 Kazar |
| 5976 | 50 | The Hunt | 0 | cannot be taken, missing NPC 14088 Seamist Researcher Chunia; cannot be handed in, missing NPC 14088 Seamist Researcher Chunia |
| 6057 | 50 | [테스트 서버] 낚시 대회 | 0 | cannot be taken, missing NPC 14322 Fishing Champion Rainbow Field in Daru Transformation; cannot be handed in, missing NPC 14322 Fishing Champion Rainbow Field in Daru Transformation |

## NPC walks without a route

The quest can be done. An NPC that should walk off walks a short way and disappears, one that should walk to a place stays where it is.

| Quest | Level | Name | NPC | Route file |
| --- | --- | --- | --- | --- |
| 1033 | 9 | Memory and Iron Golems | 4617 Jurihan | q1033_ande |
| 1897 | 13 | (old Sunbite Wilds)Missing Gautama (quest target scheduled to be deployed after the world is finished) | 7548 Gautama | q1897_mine_sunn |
| 1977 | 37 | Release the Foxes | 9380 Hasla Fox | q1977_long_sand |
| 2074 | 9 | Nymph's Trick | 7501 Mysterious Barnaby | Q2074_ande |
| 2459 | 7 | The Flood Fanatic | 8059 Nuian | q2459_ano1_gweo |
| 2459 | 7 | The Flood Fanatic | 8060 Elf | q2459_ano2_gweo |
| 2459 | 7 | The Flood Fanatic | 8061 Lakeside Flamingo | q2459_ano3_gweo |
| 2459 | 7 | The Flood Fanatic | 8062 Treeleaf Nymph | q2459_ano5_gweo |
| 2459 | 7 | The Flood Fanatic | 8063 Deer | q2459_ano4_gweo |
| 3582 | 47 | Back to the Savannah | 12318 Plains Ostrich | AIPath_272_wish1_6 |
| 3582 | 47 | Back to the Savannah | 9763 Plains Crocodile | AIPath_272_wish1_6 |
| 3582 | 47 | Back to the Savannah | 9762 Meadow Lioness | AIPath_272_wish1_6 |
| 890 | 24 | Seeing Serjan Home | 5230 Serjan | AIPath57 |
| 917 | 18 | Escapades | 5214 Uruna | q917_uruna_mahadevi |
