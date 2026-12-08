# Mages Guild

A secret Guild of mages for Vintage Story 1.22.7. Good and evil mages answer to one council, live hidden in cells
inside the world's settlements, and are hunted by the Holy Order. NPC mages cast real
[Runelore](https://github.com/sgtjohnson2-hash/runelore) spells with runes they actually carry.

Mod id `magesguild`. Needs Runelore 2.0.0. Reads [Holy Order](https://github.com/sgtjohnson2-hash/holyorder)
realms when that mod is loaded (no compile-time link).

## The Guild

- **One council for everyone.** Every wizard and witch is in the Guild, good (Lantern), grey or evil (Ember).
  The council (7 seats) sits at a hidden holding far from spawn. When a seat falls empty, the council picks
  the candidate who best keeps light and dark in balance, weighed against merit.
- **Cells.** Most mages live in settlements as ordinary villagers (a cover trade, a name), in small cells. Each cell
  has a secret meeting spot, a challenge and response pass-phrase with a hand sign, and dead drops.
- **Good and evil.** The Lantern stays hidden, heals in secret, teaches the gifted young and changes the world
  slowly. The Ember wants to break the Order by force and rule its own way. The council votes a stance every
  season: stay hidden, shadow war, or open revolt.
- **Exile.** The only way out of the Guild is exile for defying the council (deeds its stance forbids, raids
  that expose everyone). Exile is a death sentence: the exile's cell changes its words and meeting place, and
  hunters are sent for life.
- **Exposure.** Every deed carries risk. Suspicion grows faster under the Order and slower in tolerant realms;
  an exposed mage flees to the holding and later starts a new life elsewhere.
- **Kingdoms.** Realms that welcome strangers (Holy Order `Polity.WelcomesStrangers`) suspect less. A Guild that
  does good there long enough may be offered a seat at court. Nothing is scripted: it follows from what happens.

## Founding

On the first day (or `/magesguild found`), 20 mages are founded (`Guild.FoundingMages`): the 7-seat council and
3 staff at the holding, and 10 in cells spread over the settlements, good and evil founded in balance. If there
are no settlements yet, everyone waits at the holding until cells can form.

Each founding mage brings a **one-time founding pouch** of runes (`FoundingPouch` in the config, by faction).
That is the only free thing, ever. After that a mage has what it carries, and what a friend of its cell hands it.

## In game

- Every living mage has a body from the founding on. They walk, rest at night, go to cell meetings after dark and
  visit dead drops, and keep living with no player near (physics stays on; chunks on a mage's road stay loaded).
- **Travel.** In sight of players a mage walks. Unseen (no player within `UnseenRange`), a long trip is made by
  magic: a lone mage casts Teleport, a party opens a Portal, waits for the others to step through, follows and
  closes it. Both are Runelore spells that cost runes (air, balance, epsilon) and have cooldowns. No runes, walk.
- Deeds are real spells: Lantern mages heal hurt people nearby (`healother`, `cure`); Ember mages curse
  (`weaken`, `wither`) Order folk when no other Order eyes are near, and kill lone ones when the council is at war
  (or when they defy it). Everyone defends themselves. No runes, no spell.
- **Pass-phrase.** Say a cell's challenge in local chat near one of its members: they answer with the response
  and the sign, and you become a friend of the cell (their spells treat you as an ally). Friends can ask about
  *meet*, *drop*, *council*, *order* or *runes*, and hand a mage runes (right-click with runes in hand).
- **Rune crafting, for real.** By day a cell mage near home gathers loose stones, knaps blank runes on a
  knapping surface, breaks branchy leaves for a stick, grid-crafts a primitive rune wand, chops a log, crafts and
  places a rune altar 8 to 18 blocks from home, then works the altar: blanks as catalyst, a reagent (stone,
  stick, cattail or papyrus tops cut with a flint knife it knaps itself, loose quartz for balance runes, a native
  gold or silver nugget for epsilon runes), wand in hand. It makes whichever rune it
  has fewest of, up to `RuneTarget` (16). `CraftRunes: false` turns it off.
- A slain mage drops what it carried. The Guild hears of every death, and who did it.
- Exposed mages carry the watched attribute `magesguildExposed`, so other mods (the Holy Order's inquisition) can
  see them.

## Commands (admin)

`/magesguild status | log [n] | mages | cells | found [here] | addsettlement <name> [tolerant]`

## Honest limits (v0.1)

- Untested by hand in a live game. CI boots a real headless 1.22.7 server and runs the scenarios in
  `tests/MagesGuild.Scenarios`.
- The holding is a place, not a building yet. Mages don't build or farm.
- Gathering is by hand from the land within `GatherRadius` (24) of home, honouring each block's mining tier and
  tool needs; mages don't mine, dig or trade. Balance and epsilon (Teleport and Portal) need loose surface quartz
  and native gold or silver, which are scarce: where there are none nearby, magic travel still runs dry.
- Load: the Guild reports its cost to the shared load governor (`holyorder.governor.*` in the ObjectCache) and
  thinks less often when the server is busy.
- Settlements are: world spawn, Holy Order realms, and any an admin adds. Vanilla villages aren't detected.

## Building

```
VINTAGE_STORY=/path/to/vintagestory dotnet build src/MagesGuild.Mod -c Release   # -> dist/magesguild_0.1.0.zip
dotnet test tests/MagesGuild.Core.Tests
```

`lib/` holds Runelore 2.0.0 (MIT, built from sgtjohnson2-hash/runelore, itself based on RuneStory by Len Kagamine)
for compiling and for the scenario server.

## License

MIT.
