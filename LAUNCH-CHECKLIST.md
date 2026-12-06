# WoW Forever launch checklist

Things that could only be prepared, not tested, while the beta was closed. Go through them on the first evening
after launch. The client is `C:\Program Files (x86)\World of Warcraft\_forever_` (`.flavor.info` = `wowf`, confirmed
before launch).

## 1. Setup and addon install
- [ ] Start the app. The bar above the search box shows `_forever_ (Forever)   not installed` → **Install addon**.
- [ ] `_forever_\Interface\AddOns\WoWOracle` exists afterwards; the bar shows `✓ 0.13.0` in green.
- [ ] In game, the addon is listed and **not** "out of date". The TOC says `## Interface: 16001` (beta). If the
      release client has a new interface number (`/dump select(4, GetBuildInfo())`), update the TOC, rebuild, Update addon.
- [ ] The leftover `_classic_beta_` folder is ignored (shown nowhere). Delete it if Battle.net left it behind.

- [ ] Move and resize the window, Exit from the tray, start again: it opens in the same spot and size (maximized too).

## 2. `/oracle debug` (post the output)
- [ ] Client version / build / interface.
- [ ] Talents: `C_Traits`, `C_ClassTalents`, `INSPECT_TRAIT_CONFIG_ID`, trait talents count.
- [ ] Professions: `GetNumSkillLines + GetSkillLineInfo`, `GetProfessions`, `GetNumTradeSkills + GetTradeSkillRecipeLink`,
      `GetNumCrafts + GetCraftRecipeLink` (enchanting), `C_TradeSkillUI.GetAllRecipeIDs`. The `skills:` line should list
      your professions with rank/max.
- [ ] Bags: `C_Container.GetContainerItemInfo` or `GetContainerItemInfo`.

## 3. Character sync (crafting planner)
- [ ] Log in, open each profession window once, open the bank once, then `/osync`.
- [ ] Chronicle shows "Synced from the game: <name> — <profession> x/y, N items in bags and bank".
- [ ] Crafting → Level a profession: your character is in the list; skill now / goal fill in; the note shows
      "N known recipes" and "bags + bank".
- [ ] Materials "have" counts match your bags.
- [ ] Enchanting (Craft window in Classic) also reports known recipes.

## 4. Own gear sync
- [ ] A gear set and a talent set named exactly after your character appear (Chronicle: "Gear and talents from the game").
- [ ] Change a piece of gear → `/osync` → the set updates within a few seconds.
- [ ] A copy under another name ("<name> Alt SP") is left alone.

## 5. Quests and talent trees from the client
- [ ] `/oracle quests` counts quests; after a restart the Chronicle lists quests added that the data didn't have.
- [ ] If the client build is newer than wago's data, talent trees from the client apply (Chronicle line). Otherwise wago's are used.

## 5b. New world data (addon 0.8.0, only what the data lacks)
- [ ] Chronicle: "Addon's known-data list updated (_forever_ …)". `Interface\AddOns\WoWOracle\Known.lua` is no longer the `WoWOracleKnown = nil` placeholder.
- [ ] In game `/reload`, then `/oracle seen`: second line shows the known list (npcs, placed, objects, quests, vendors, sourced ranges).
- [ ] Target a few NPCs in a Forever-only zone (Mount Hyjal, Zephras Isle…) and a vendor there; kill and loot some mobs. `/oracle seen` counts go up; in an old zone they stay at 0.
- [ ] `/osync` → Chronicle: "From the game: … new NPCs · … vendor items · … drops". The new NPC shows on the map, its drops in the item's sources.
- [ ] If loot never counts: `/dump GetLootSourceInfo` must be a function (otherwise only your dead target counts).

## 5c. Base stats (addon 0.9.0)
- [ ] `/oracle base` prints your base stats; after `/osync` the Chronicle says "From the game: … base-stat level".
- [ ] Calculator with that class, race and level and blank naked stats: the note says "Naked stats recorded in game at level N".
- [ ] Take all gear off once: `/oracle base` mentions health and mana; **Copy recorded** gives CSV with naked health/mana.
- [ ] Make the class/race combinations you're curious about (Tauren Warrior…) and log each in once.

## 5d. Trainer skills (addon 0.10.0)
- [ ] Open a profession trainer, then `/oracle trainer`: "read N recipes from this trainer". The trainer window's
      filter (available / unavailable / used) is the same as before you opened it.
- [ ] `/osync` → Chronicle: "From the game: … N trainer skills".
- [ ] That trainer's recipes show their skill without **~** on the item page; Level a profession uses them.
- [ ] Compare a few against the trainer's "Requires <profession> (N)" line.

## 5e. Forever dungeons and map search (app 1.1.7)
- [ ] Loot: The Drowned City lists Zul'Alai, Var'Taka, Captain Dreadrise… After a run with the addon on and `/osync`,
      the bosses you killed show their drops.
- [ ] Map: search "freewind", "shimmering", a Riverglades subzone and an NPC; each opens the zone with a marker on the spot.
- [ ] Addon 0.11.0: spend a minute in a subzone the search shows as "(whole zone)" (Faol's Rest), `/osync`: the
      Chronicle says "From the game: 1 subzone on the map" and the search puts a marker there.

## 5f. Ore & herbs (app 1.1.13, addon 0.12.0)
- [ ] First start rebuilds the game data (schema 30). Map → **Ore & herbs**: Mining lists Copper 1 … Rich Thorium 275,
      Herbalism Peacebloom 1 … Black Lotus 300; your skill's row is gold.
- [ ] Pick Copper Vein: the map opens on its best zone with copper dots; the zone list under it opens other zones with dots.
- [ ] Map search "tin" / "peacebloom" opens the guide on it. **Clear** takes the dots off.
- [ ] In game, mine or pick a few nodes in a Forever zone (Riverglades), `/osync`: the Chronicle says
      "… ore/herb spots on the map" and the node shows there (a new name lists with skill "?").

## 5g. Recipe trainers (app 1.1.16)
- [ ] First start rebuilds the game data (schema 32). Heavy Runecloth Bandage: **Taught by** Doctor Gregory Victor
      (Arathi Highlands) and Doctor Gustaf VanHowzen (Dustwallow Marsh), skill 290, quest Triage; requires 290, no "~".
- [ ] Professions → First Aid: Runecloth Bandage says "from Doctor Gregory Victor (Arathi Highlands) or …".
      Alchemy Greater Mana Potion names Rogvar / Kylanna Windwhisper.

## 5h. NPC spawns (app 1.1.19, addon 0.13.0)
- [ ] First start rebuilds the game data (schema 34). Map search "Harvest Golem": Westfall opens on the whole map with a
      red dot on each spawn and no marker; a dot's tooltip says "27 spawn points in Westfall".
- [ ] An item "Dropped by" a mob → View on map: the same red dots. A single-spawn NPC (a trainer) shows the marker.
- [ ] In a Forever zone, walk up to a few of the same Forever mob in different places (target or mouse over them up
      close), `/osync`: the Chronicle says "… NPC spots on the map"; map search on it shows the dots.

## 5i. Upgrade list (app 1.1.22)
- [ ] Gear → Upgrades on a slot → **+ List** on two items: the **Upgrade list (2)** tab shows them with slot, gain and source; the tabs swap between Totals, Upgrades and the list.
- [ ] Tick one: it greys out and moves down after a refresh; **Clear got** removes it. **Equip** on the other puts it
      in the slot and ticks it. Another gear set has its own (empty) list; restart keeps them.

## 5j. Faction filter (app 1.1.25)
- [ ] First start rebuilds the game data (schema 36). Upgrades on the head of a level 60 Horde paladin or warrior:
      **Horde only** is ticked and Helm of Heroism comes from Mokvar (Orgrimmar), with no Soulforge Helm (Ironforge);
      untick it and the Alliance quests show too. An Alliance set says **Alliance only**.

## 5k. Mats cost (app 1.1.26)
- [ ] With an Auctionator scan: Recipes → Enchanting "weapon": each recipe has a gold **Mats ≈ …** line, the sum of
      its priced reagents ("(1 without a price)" when some have none). The craft list's rows say "mats ≈ …", with
      the total and each for more than one craft.

## 5l. Ore and herb spots from VMaNGOS (app 1.1.27)
- [ ] First start rebuilds the game data (schema 37) and the status says "Downloading ore and herb spots…";
      `cache\sources` has a `vmangos-objects-db-….tsv` (~1.5 MB) and no zip.
- [ ] Map → Ore & herbs → Rich Thorium Vein: Azshara, Winterspring, Eastern Plaguelands (~40 spots), Burning Steppes,
      Un'Goro Crater and Western Plaguelands. Black Lotus shows Burning Steppes, Eastern Plaguelands, Winterspring, Silithus.

## 5m. Sync reloads (app 1.1.28, addon 0.13.1; `/osync` from 1.1.29, addon 0.13.2)
- [ ] In game, `/osync`: the UI reloads at once and `WTF\Account\…\SavedVariables\WoWOracle.lua` gets the current
      time (0.13.0 reloaded from a timer, which the client ignored, so nothing was written until a typed `/reload`).

## 5n. Farming (app 1.1.30)
- [ ] First start rebuilds the game data (schema 38). Map → **Farming**: the level is the gear set's; at 60 the
      Eastern Plaguelands plaguebats are near the top (~20s a kill), no town guards. Hover: the best drops with chance
      × price. Click one: its zone opens with a red dot on each spawn. Change the level or tick Elites: the list follows.
- [ ] (1.1.32) Rows say "rare ≈ …" for drops under 5%, which don't count toward the order; the hover says what the
      rare drops add on average. At 60 the Twilight cultists (rare greens) are no longer near the top.
- [ ] Newer `wowf` build downloaded (status line / Chronicle); first-start card shows while building on a fresh PC.
- [ ] Talents are Forever's (e.g. Mage Arcane top row: Wand Specialization, Arcane Focus, Improved Channeling, Missile Barrage).
- [ ] Learned items are now in the real data (no "Learned from the game client" descriptions on common items).

## 5o. Fights (app 1.2.4, addon 0.14.3)
- [ ] No "WoWOracle has been blocked from an action" popup in or out of combat (0.14.0 registered the combat log).
- [ ] Fight a mob for 15 s+; a few seconds after combat `/oracle fights` says 1 saved. `/osync`.
- [ ] Calculator → **Fights**: the fight is listed (zone, target and level, length, damage, DPS). Pick it: game vs
      calculator for damage, per second and burst; the sheet when it started; spell by spell casts, per cast and
      damage. Auto Attack is per second; Judgement casts count for Judgement of Righteousness; procs the calculator
      doesn't know are named in the notes with their damage.
- [ ] **Use my in-game sheet** moves the calculator's numbers toward the game's. A second fight with the same gear:
      **Add up fights** counts both.
- [ ] A duel or battleground fight shows under **Players**; untick **Mobs** to see only those. Its damage is that
      fight's, not the whole battleground's (0.14.1 saved the meter's session total; those fights are hidden), it
      lists your targets, and the sheet and buffs aren't empty (read out of combat before the fight).
- [ ] Heal in a fight: the list shows healed and HPS; the summary has Healing, per second and overhealing; the spell
      table has a gold **Healing** heading with Flash of Light / Holy Light priced per cast.
- [ ] A battleground fight has `stat=` lines (the sheet kept from before) and its boss or elite shows as "vs a boss" /
      "vs an elite" when the client hides its name.
- [ ] Seal casts aren't counted as casts of the seal's proc; Consecration counts its hits each second (8 a cast).

## 5u. What an enchant gives (app 1.3.1)
- [ ] Recipes → Enchanting: each enchant has a green line ("+12 Spell Power", "Spell Power +30", "Crusader").
- [ ] Click a recipe (on its text too): a box below opens with the full description ("…heals for 75 to 125 and
      increases Strength by 100 for 15 sec."); hovering the green line shows the same. Crafted items have no box.
- [ ] (1.3.2) Enchanting, filter "spell power": 8 recipes (Spellblasting, Greater Spellpower, Grand Arcanist and
      Sorcerer too, not just the 4 with it in the name); "spell damage" finds Winter's Might.

## 5t. Upgrade list from search (app 1.3.0)
- [ ] Search an item, Ctrl+Shift+Enter on it: a toast says it's on the set's upgrade list; Gear → Upgrade list shows
      it in its slot with its source (quest, drop, vendor).
- [ ] Ctrl+Shift+click in the search list and in the loot lists does the same; the item page has *Add to upgrade list*.

## 5s. Gear set compare and saved sets (app 1.2.10)
- [ ] Calculator → Sim → **Add a gear set**: the calculator's set comes first; add up to three, then the button hides.
      Each column has a picker and ✕; the picks stay after a restart.
- [ ] Rows: per second at 15 s and 1 min, "Against the first", stats, and "Worth of a point" with the best stat
      at (1.00). Healing mode shows healing, Intellect and spell crit instead.
- [ ] Changing talents, buffs or the target reruns it without freezing the window.
- [ ] Gear → **Saved sets**: all gear sets and talent sets (every class). Deleting an imported character's gear set
      also deletes its talent set; deleting a class's last talent set leaves an empty "Main".

## 5r. Seals and proc talents (app 1.2.9)
- [ ] Paladin with a main-hand weapon: Calculator weapons list "Seals: holy damage on your hits" (Command, Righteousness,
      Fury with per hit and DPS). With Vengeance the notes say "counted as always up at 5 stacks".
- [ ] Sim: opens with a seal, then its judgement; "Seal of Command" has its own row. Untick it: Judgement of Command
      stops (it needs its seal) and the next seal takes over.
- [ ] Fights: a seal's damage row is priced per second.

## 5q. Power from Intellect (app 1.2.8)
- [ ] Paladin with Champion of the Light 5/5: the sheet's spell power is 60% of Intellect higher (healing isn't).
- [ ] Shaman: Mental Quickness 2/2 adds 30% of Intellect to spell damage and healing; Mental Dexterity 3/3 adds
      100% of Intellect to attack power.

## 5p. Sim (app 1.2.7, addon 0.14.4)
- [ ] Your ranks: Holy Light rank 8 (not 9), Flash of Light rank 6; Exorcism and Holy Wrath start unticked ("only on
      Undead and Demons": the spellbook has the Undead-only versions).
- [ ] Set bonuses: with 2 pieces of Champion's Vindication the Calculator notes "Set bonuses counted" and spell power
      is 23 higher; a proc bonus (Lightforge 5) is listed as not counted.
- [ ] After a login with addon 0.14.4 and `/osync`: spells you don't have (Seal of Martyrdom's judgement, other
      classes' runes) start unticked with "not in your spellbook"; Light's Vigil isn't in the damage list.
- [ ] Calculator → **Sim**: the class, race, gear, talents and target picks stay at the top; the summary shows 6 s,
      15 s, 1 min and 3 min with per second, mana used and when you'd run out.
- [ ] Paladin damage: one judgement at a time (Judgement of Command with Seal of Command's rank), Consecration
      "8 hits a cast" every 8 s, Hammer of Wrath unticked (below 20% health). Ticking it adds it.
- [ ] Untick a spell: it leaves the rotation and stays unticked after a restart (per class, damage and healing apart).
- [ ] **Healing**: Holy Light, Flash of Light, Holy Shock; no white hits. **Count mana** makes the minute shorter on casts.
- [ ] Changing gear, talents or buffs on the Calculator tab changes the sim.

## 7. Content to follow up
- [ ] Lore for Forever's new zones (Mount Hyjal, Zephras Isle, Riverglades, Shen'dralas, Darkspear Islands) in `src/WowCompanion.Core/Lore/zones.json`.
- [ ] A Forever quest source (Wowhead Forever?) to replace or top up the CMaNGOS Classic quests.
