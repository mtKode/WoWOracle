# WoW Oracle

**A pocket companion for WoW Forever.** Search every item, recipe, spell and quest, plan your talents and gear,
level a profession the cheapest way, look up dungeon loot and keep notes, all in one small window that sits next
to the game. An optional in-game addon keeps it in sync with your character.

> Free and fan-made. Not affiliated with or endorsed by Blizzard Entertainment. No game data or art is included:
> the app downloads it on your PC. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

---

## Contents

- [Getting started](#getting-started)
- [The in-game addon](#the-in-game-addon)
- [Searching](#searching)
- [The pages](#the-pages)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Questions and troubleshooting](#questions-and-troubleshooting)
- [Where the data comes from](#where-the-data-comes-from)
- [For developers](#for-developers)

---

## Getting started

1. Download the latest `WoWOracle-<version>.zip` from the **Releases** page and unzip it somewhere it can stay (a games
   folder, Documents…; not Downloads). Keep the `addon` folder next to the exe.
2. Run **`WoW Oracle.exe`**. Nothing to install, no .NET needed. Windows SmartScreen may warn because the exe isn't
   signed: click **More info → Run anyway**.
3. The first start downloads the game data (items, spells, talents, maps, where things drop) and puts it together.
   That takes a minute or two. After that the app opens right away and checks for new game builds by itself.
4. The bar above the search box shows the WoW Forever install it found. Click **Install addon** to put the
   addon into the game (see below). If WoW isn't in a usual place, click **Browse…** and pick your World of Warcraft
   folder.
5. Once the addon is set, the same bar offers **Add to Start menu**, so Windows search (and launchers like
   PowerToys Run) find the app. If you move the folder later, the shortcut follows on the next start. No to that?
   The **Addon** button at the bottom right offers it again.

**Ctrl+Shift+\_** hides the window to the tray and brings it back, even while you're in the game. Press **/**
anywhere to start a new search.

## The in-game addon

The addon is optional, but it makes the app *know you*: your gear, talents, professions and bags show up by
themselves. It only works with WoW Forever, and it never sends anything anywhere: the game saves its data to your
own disk and the app reads it from there.

**Install:** click **Install addon** in the app (or **Addon** at the bottom right later, which also offers
updates). In game, `/reload` or restart, and tick *WoW Oracle* in the AddOns list if it's off.

**What it does by itself**

| | |
|---|---|
| **Your gear and talents** | Kept as a gear set and a talent set named exactly after your character. Sets with any other name are never touched, so copy one ("… Alt SP") to experiment. |
| **Base stats per class, race and level** | Your naked base stats (Str, Agi, Sta, Int, Spi without gear or buffs) at every level you reach, for every character. The Calculator uses them instead of its estimate (in between recorded levels it fills the gap). Take everything off once to also record base health and mana. **Copy recorded** in the Calculator gives the whole table as CSV. |
| **Professions, recipes, bags and bank** | Feed the profession planner: your skill, the recipes you know and the materials you have. Open each profession window and the bank once. |
| **Where subzones are** | While you're in a subzone, your spot is noted every few seconds and averaged, so the map search can place subzones the game data has no spot for (new Forever places like Bandarion Keep). |
| **Where Forever's NPCs stand** | Each spot you come close to one of Forever's own NPCs (the Classic data has every spawn of the others), so the map can dot all the places it stands or roams. |
| **Ore and herbs you gather** | The node's name and where you stood, so the map's **Ore & herbs** layer learns the spots in zones its Classic data doesn't have (Forever's own). |
| **Trainer skills** | The skill each profession trainer teaches a recipe at, read whenever you open a trainer. The game data doesn't have it, so until then the app assumes a recipe's yellow skill (shown with **~**). |
| **Your fights** | Every fight you're in (entering to leaving combat): your casts with their times and, from the game's damage meter, your damage and healing per spell, with the gear, talents, buffs and character sheet you had, for the Calculator's **Fights** tab. The last 30 are kept in game; the app keeps them all. |
| **New quests, NPCs, vendors, loot and items** | Things the app's data doesn't have yet (new Forever zones, quests and recipes) are recorded once and added to the app: quest givers and rewards, NPCs on the map, what vendors sell, what mobs drop with a drop chance from your own kills, and the names and stats of new items you carry, craft, loot or see at a vendor. Things the app already knows are not recorded. |

The game writes the addon's data when you **log out** or **/reload**; the app picks it up within seconds and says
what came in, in **Oracle's Chronicle** (the scroll at the bottom left).

**Commands**

| Command | What it does |
|---|---|
| `/osync` | Save now and reload, so the app gets your latest state right away (also `/oracle sync`) |
| `/oracle` | Copy your character (also the **Oracle** button on your character window) |
| `/oracle t` | Copy the player you're targeting (also the **Oracle** button on the inspect window) |
| `/oracle base` | Your base stats right now, and how many class/race/level combinations are saved |
| `/oracle trainer` | Reads the open trainer again and says how many recipe skills are saved |
| `/oracle quests` · `/oracle seen` | How many new quests / NPCs, vendors and loot sources are waiting for the app |
| `/oracle fights` | How many recorded fights are waiting for the app (`/oracle fights clear` empties the list) |
| `/oracle debug` | Prints what the client supports; handy for bug reports |

To bring in someone else's character: inspect them, click **Oracle**, press Ctrl+C, then in the app go to
**Gear → Import character** and paste. You get a gear set and a talent set named after them. **Gear → Saved sets**
lists every gear set and every class's talent sets, to delete the ones you're done with (deleting a gear set also
deletes the talent set with the same name, unless you untick that).

## Searching

Type in the search box at the top. Items and quests show as you type; **↑ ↓** (or Tab) move, **Enter** opens,
**Esc** closes the list.

Plain words search names. Add **filters** anywhere to narrow it down; they all have to match:

| Filter | Example | Finds |
|---|---|---|
| Stats | `stat:str` · `stat:sp,crit` | Items with the stat(s), best first |
| Slot | `neck` · `2h` · `slot:offhand` | Items for that slot (bare slot words work next to another filter) |
| Type | `type:plate` · `type:sword` | Armor or weapon type |
| Quality | `q:epic` · `q:rare+` | Item quality |
| Level | `lvl:50-60` · `lvl:<40` · `ilvl:60+` | Required level or item level |
| Class | `class:mage` | Items the class can use |
| Quest | `quest:defias` · `quest:"the defias brotherhood"` | Quest rewards |
| Source | `from:ragnaros` | Dropped, sold or found by that NPC or chest |

Example: `stat:str q:rare+ lvl:40-50 waist`. The **?** button in the search box lists every filter and stat name.

**Suggestions as you type**: start a filter and the list offers to finish it. `st` suggests `stat:`, `stat:cr` suggests
`stat:crit`, `q:` lists the qualities, `from:rag` finds *Ragnaros* and `quest:defias` finds the quest titles.
Press **Tab** to take the suggestion (or click it); inside a filter **Enter** takes it too. A finished filter
becomes a chip right away.

A finished filter turns into a coloured **chip** when you type a space. To change one, press **←** at the start
of the text to step onto the chips: **← →** pick one, **Del** removes it, **Enter** edits it. Or click a chip
(double-click to edit) or its ×.

In the results: **Shift+Enter** (or Shift+click) puts the item in your current gear set, **Ctrl+Enter** (or
Ctrl+click) adds its recipe to your craft list, **Ctrl+Shift+Enter** (or Ctrl+Shift+click, also in the loot lists, or
*Add to upgrade list* on the item) puts it on the gear set's upgrade list with where it comes from.

**Season of Discovery leftovers** and test items are in Forever's game files but not in the game, so they're hidden.
The checkbox at the top of the **?** card shows them again.

## The pages

The tabs on the left side of the window (or **Ctrl+1 … Ctrl+0**, **Ctrl+M**).

### Items (Ctrl+1)
Everything about an item, like the game's tooltip: stats, effects, set bonuses, and **where to get it**: who drops
it and how often, which vendor sells it, which quest rewards it, with zone and map coordinates (**View on map**).
Also what it's crafted from and what it's used in. Quests from the search show who gives them, where, the chain
and the quest text. Hold **left Alt** over any item anywhere in the app to compare it with your gear set.

### Recipes (Ctrl+2)
All recipes of a profession with their reagents, what they make and the skill colours (orange, yellow, green,
grey). With auction prices, each recipe also shows what one craft's mats cost (**Mats ≈ 72g 4s**), and the
craft list shows it per recipe too. Filter by recipe or reagent name (or what an enchant gives: *spell power*, *agility*), sort, and press **+ Craft list** (or Ctrl+Enter) to queue one.
Enchants show what they give in green (**+12 Spell Power**, **Crusader**); click the recipe (or hover the green line)
for the full description, procs included.

### Crafting (Ctrl+3)
- **Craft list**: what you plan to make, with one shopping list for everything. Tick recipes off as you craft them.
- **Level a profession**: pick a profession and a goal, and the Oracle plans the cheapest route skill point by
  skill point, with the shopping list (need · have · still to get). With the addon, your skill, known recipes
  and bag/bank contents fill in by themselves. Options: vendor recipes, found recipes, making sub-parts
  (bolts, cured leather…) and smelting your own bars. Trainer checkpoints are marked. A trainer recipe's learn skill
  is only known once you've opened that trainer with the addon on; before that the plan assumes its yellow skill,
  and says so when it has to use one earlier.

### Spells (Ctrl+4)
Every class spell with its real numbers per rank: damage, cost, cast time, cooldown, range, effects. Filter by name
or description.

### Talents (Ctrl+5)
Forever's talent trees. Left click adds a point, right click removes one, hover to read a talent. Keep several
**talent sets** per class (new, duplicate, rename). **Share / import** gives you an Icy Veins and a Wowhead link
for the build on screen, and takes a link from a friend as a new set. **Copy text** gives a readable build for
chat. Show one tree at a time or all three; they grow with the window.

### Gear (Ctrl+6)
**Gear sets**: put items in slots and see the totals. **Enchant** on an item picks an enchant, oil or kit for it.
**Upgrades** on a slot lists better items for it, scored by the stats your set already leans on, with where each
one drops (toggle raid, dungeon and world drops, and **Plate only**: just the heaviest armor your class wears at the
set's level, and **Alliance only** / **Horde only**: no quests or vendors only the other faction has, both on by default). The nearest come first: quests, vendors, crafting and dungeons,
then world drops, then gear that needs Honored reputation or more, with raids and other endgame gear (raid
quests, raid-token quests, PvP rank) last, and **Equip** tries it on. **+ List** puts it on the set's
**Upgrade list** (a tab next to *Totals* and *Upgrades* on the right): the items you want to go and get, with the slot, the gain and where it comes
from; tick them off when you have them (equipping from the list ticks it too), **Clear got** tidies up.
**Import character** pastes a copy from the addon.

### Calculator (Ctrl+7)
Pick class, race, level, a gear set and a talent set, add buffs and consumables, choose a target level, and see
your full character sheet (hit, crit, spell power, healing power, attack power…) and what your spells do:
damage per cast and DPS, or for heals the healing per cast, HPS and healing per mana (heals over time and shields
like Power Word: Shield too), with the talents that changed it. Below it, **Your damage spells / Your heals** lines up
every spell of that kind side by side (per cast, per second, per mana, and what 100 more power adds), so you see
which ones scale best with spell power, healing power or attack power. Tick **Ranks of this spell** to compare its
ranks instead (handy for picking an efficient downrank). Compare races, and save calculations to compare later. Type your naked
stats from the character screen for exact numbers.

**Sim** (the tab next to *Calculator*, same character, gear, talents, buffs and target): the character's potential
damage, or healing, over 6 seconds (burst), 15 seconds, a minute and three minutes. Every spell at your best rank,
priced by the calculator, cast as often as its cast time, cooldown and the global cooldown allow, the ready spell
that does the most per second first, with your white hits alongside. Spell by spell: per cast, casts, share, and the
first 15 seconds cast by cast. It uses the spells in your spellbook (synced by the addon, 0.14.4+; the game data
also holds spells WoW Forever doesn't use) at the ranks you know, and a seal's judgement only with that seal; others start unticked, as do
spells for a low-health or Undead target. Untick spells you don't use.
Mana isn't counted unless you tick *Count mana* (it still says when you'd run out). It's what the character could do,
not what a fight gives: *Fights* shows where the calculator's numbers are off.
**Compare gear sets** (in the Sim, *Add a gear set*, up to three): your saved sets side by side with the same class,
race, level, talents and buffs (each with its own set bonuses): per second over 15 s and a minute, against the first,
the stats that matter, and what a point of each stat is worth (Strength, Agility, Intellect, attack power, spell
damage, 1% crit and hit; for healing, healing power, Intellect and crit), next to the set's best stat a point.

**Fights** (the tab next to *Sim*): the fights the addon recorded, each replayed through the calculator with
the gear, talents and buffs you had, for the same casts. Next to each other: the game's damage and the calculator's,
over the whole fight, per second and in the first 6 seconds (burst); your in-game sheet (attack power, crit, spell
power, hit) next to the calculator's; and spell by spell the casts, damage per cast (per second for white hits) and
damage. Where the two part, the calculator has something to fix. The game's numbers come from its damage meter (addons
can't see single hits on WoW Forever), so crits and misses are inside the averages. **Add up fights with the same gear
and talents** makes the averages steadier; **Use my in-game sheet** prices the casts with the game's own numbers, so
only the spell math is compared. Healing (addon 0.14.3+) is compared the same way, below the damage; the game counts
only what landed (no overhealing), so its healing runs lower than the calculator's, about by your overhealing.
Mobs give the clean comparison (their level is known); against players their armor isn't, so physical hits run lower.

### Loot (Ctrl+8)
Dungeon and raid loot, AtlasLoot style. Search a dungeon, raid or boss, pick a boss and see its drops by type
(gear, recipes, quest items) with real drop chances. **Quests** at the top of a dungeon lists the quests for it
and their rewards. WoW Forever's own dungeons (The Drowned City, Blackmaw Hold…) are listed with their bosses from
the game client; their loot fills in from your own kills with the addon on.

### Notes (Ctrl+9)
Notes for later (a vendor to visit, a recipe to buy, a reset) with optional **reminders**: "18:30", "tomorrow
9:00", "in 2h", repeating daily or weekly. Reminders pop up even when the app is hidden in the tray, and the
taskbar button flashes until you look; missed ones are named when you bring the window back.

### Journal (Ctrl+0)
A page per zone: a short lore summary and **Tales of the zone**, the quest chains worth following there (their
steps, where they lead, the rewards). Filter Alliance / Horde. The Oracle also points out quest rewards in the
zone that would beat what your gear set wears.

### Map (Ctrl+M)
The game's own zone maps, fully explored. Scroll to zoom, drag to move, coordinates under the mouse like in game.
**View on map** buttons all over the app open the right zone with a marker. The search box above the zone list
finds zones, subzones (Freewind Post, The Shimmering Flats), towns, flight masters, NPCs, ores and herbs, and marks the spot.
An NPC that spawns in several places (mobs, wandering rares) shows as a red dot on every spawn in that zone instead of
one marker, from the map search and from **View on map** on a "Dropped by" or "Sold by" line. Forever's own NPCs get
their dots as you meet them with the addon on.
**Farming** (next to *Zones* and *Ore & herbs*): mobs from 10 levels below your level to 1 above, ranked by the vendor
gold a kill gives on average: the coin it drops, its greys at the vendor, and other drops at the vendor or, with
an Auctionator scan, the auction house. Only drops of 5% or more count toward the order (steady income); rarer
ones, like a rare mat or a green, show apart as "rare ≈ …". Hover a mob for its best drops; click it for its spawns on the map.
Classic drop rates: WoW Forever's own mobs aren't in it.

**Ore & herbs** (next to *Zones*) is a Mining and Herbalism guide: every ore or herb with the skill it needs and
the zones with the most of it, your current one in gold. Pick one and the map shows a dot on every spot where it can
spawn; the list under it opens the other zones that have it. Rare veins (Silver, Gold, Truesilver) spawn now and
then on the common ore's spots, so their dots say where to look. Forever's own zones fill in as you gather there
with the addon on.

### Oracle's Chronicle
The scroll at the bottom left: everything that changed this session (new game data, what the addon brought in)
and every message the app showed. It opens by itself when there's news.

## Keyboard shortcuts

| Keys | |
|---|---|
| **Ctrl+Shift+\_** | Hide to the tray / bring back (works from in game) |
| **/** | New search |
| **Ctrl+1 … Ctrl+9, Ctrl+0, Ctrl+M** | Items, Recipes, Crafting, Spells, Talents, Gear, Calculator, Loot, Notes, Journal, Map |
| **↑ ↓ · Tab · PgUp PgDn** | Move through any list, also while typing in its filter box |
| **Tab** in the search box | Take the filter suggestion (when the list shows one) |
| **Enter** | Open the highlighted result |
| **Shift+Enter / Shift+click** | Put the item in your gear set |
| **Ctrl+Enter / Ctrl+click** | Add its recipe to your craft list |
| **Ctrl+Shift+Enter / Ctrl+Shift+click** | Put the item on your gear set's upgrade list |
| **← at the start of the search text** | Step onto the filter chips (then ← → Del Enter) |
| **Hold left Alt** | Compare the item under the mouse with your gear set |
| **Esc** | Close the list / clear the search |

## Questions and troubleshooting

**The app doesn't find WoW.** Click **Browse…** in the bar above the search box and pick the *World of Warcraft*
folder (the one with `_forever_` inside).

**The addon is "out of date" in game.** Tick *Load out of date AddOns* in the AddOns list, and update the app:
new versions bring an updated addon and offer **Update addon**.

**Nothing comes in from the game.** The game only saves when you log out or `/reload`; `/osync` does it on
demand. Check the Chronicle, and that the addon is ticked in the AddOns list.

**An item or quest is missing.** The app's data is updated whenever a new game build appears. New Forever content
fills in as you play with the addon installed.

**Start over.** Close the app and delete `%LOCALAPPDATA%\WowCompanion`. Keep `user.sqlite` from that folder if you
want to keep your gear sets, talent sets, notes and craft list.

**The WoW font.** The app uses the game's Friz Quadrata font when it finds your WoW install. If not, put the font
file in a folder named `font` next to the exe.

## Where the data comes from

- Items, spells, talents, maps and icons: the game's own files for WoW Forever (and Classic Era for a few missing
  items), via [wago.tools](https://wago.tools).
- Drops and drop chances, vendors, quests, NPCs: the [CMaNGOS](https://github.com/cmangos/classic-db) Classic
  database, topped up with what the addon sees in game.
- Ore and herb spots: the [VMaNGOS](https://github.com/vmangos/core) 1.12 database (its daily snapshot; only the
  object spawns are kept), plus CMaNGOS and the nodes you gather.
- Auction prices (optional): the [Auctionator](https://www.curseforge.com/wow/addons/auctionator) addon's last
  scans, read from its saved file when it's installed. Prices show next to items (search, item pages, loot,
  upgrades, reagents, shopping lists) and the profession planner uses them to pick the cheapest route. Scan the
  auction house with Auctionator now and then; the age of the prices is shown. With several realms, pick one under
  Level a profession → Materials.
- Zone lore: written for this app.

Everything is downloaded once and kept on your PC; only new game builds are fetched again.

## For developers

To build it yourself: Windows with the [.NET 10 SDK](https://dotnet.microsoft.com/download), then

```
git clone <this repository>
cd WoWOracle
dotnet run --project src\WowCompanion.Desktop
```

`.\publish.ps1` makes the same zip as the Releases page (in `dist\`). Building, releasing, the data pipeline, the addon's file formats and how the numbers are worked out:
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

The app's own code is MIT licensed ([LICENSE](LICENSE)). World of Warcraft names, data and art belong to Blizzard
Entertainment and are not covered by it.
