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

- Mage bodies appear where they live once a player comes within `SpawnRange` (96 blocks). They walk, rest at
  night, go to cell meetings after dark and visit dead drops.
- Deeds are real spells: Lantern mages heal hurt people nearby (`healother`, `cure`); Ember mages curse
  (`weaken`, `wither`) Order folk when no other Order eyes are near, and kill lone ones when the council is at war
  (or when they defy it). Everyone defends themselves. No runes, no spell.
- **Pass-phrase.** Say a cell's challenge in local chat near one of its members: they answer with the response
  and the sign, and you become a friend of the cell (their spells treat you as an ally). Friends can ask about
  *meet*, *drop*, *council*, *order* or *runes*, and hand a mage runes (right-click with runes in hand).
- A slain mage drops what it carried. The Guild hears of every death, and who did it.
- Exposed mages carry the watched attribute `magesguildExposed`, so other mods (the Holy Order's inquisition) can
  see them.

## Commands (admin)

`/magesguild status | log [n] | mages | cells | found [here] | addsettlement <name> [tolerant]`

## Honest limits (v0.1)

- Untested by hand in a live game. CI boots a real headless 1.22.7 server and runs the scenarios in
  `tests/MagesGuild.Scenarios`.
- The holding is a place, not a building yet. Mages don't build, craft runes at an altar, or farm.
- Mages away from every player live on in the Guild's records (suspicion, study, votes), but nothing in the world
  changes unless a body is there to do it. A body that moved home while no player watched reappears at its new
  home the next time a player comes near: off-screen travel, not a rescue.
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
