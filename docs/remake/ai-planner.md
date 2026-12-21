# A computer player that does not cheat [plan; the maintainer's decisions 2026-12-21; nothing built]

The plan for a mod that replaces how the base game's computer player finds and serves its economy's needs, so that it
plays a strong free game with the means a player has. It keeps the original's site search, streets, expansion mechanics
and fighting. The original's planner is specified in sadk-resurrected `docs/sim/ai-player.md` (`ai-player.md §n` below);
the surfaces a mod changes it through are [mod-surface.md](mod-surface.md) §4.4 and [mods.md](mods.md) §14. Addresses
`S <address>` are in `/sadk_noav.exe`.

Tags: **[decided]** the maintainer's decision of 2026-12-21; **[plan]** a proposal that follows from the decisions;
**[known]** read in the code or the specification named; **[TODO]** to check or to decide before the part is built.

Contents: §1 why, §2 what fair means, §3 goals, §4 the economy's ladder, §5 flows, §6 what a goal does about a deficit,
§7 what the planner knows of the ground, §8 tools, §9 difficulty, §10 what the mod stands on, §11 measuring,
§12 the order of work, §13 open.

## 1. Why

The original's computer player starves its own economy [known]:

- **Needs come from the clock and the stock, not from flows.** `NeedCreation::Update` S 0058d370 asks for the smithies'
  inputs above 300 s of game time, for the second carrier's from 800 s and for coins above 1200 s, and adds a producer of
  the two construction goods when their stock falls under a quota of the territory (`ai-player.md` §3.3). A new building
  asks for one producer per input, whatever the rates are (S 00596ba0). The construction score weighs a good by its stock
  below 100 (`SelectConstruction` S 00593190, §3.5): a good used as fast as it arrives looks like one nobody uses.
- **The result is a loop.** A mine uses one food per mined good, and nothing works out how many food producers a mine
  needs. The mines stand still for want of food, the smeltery for want of coal, the tool smithy for want of iron; every
  new worker takes a tool, and a producer is only chosen when its worker can be staffed (`CanStaffProducer` S 00592df0).
  Saves of the original show a Bavarian or Scottish computer player making 12 to 16 tools by tick 45,000, and the
  remake's port 13 to 23 (`ai-player.md` §9.1).
- **Military goods compete with the tool chain.** The 300 s stage asks for the inputs of the first soldier goods without
  a look at the tools, so the first tools staff buildings that are of no use yet.
- **Its only gift to itself is a rescue.** With a tool stock of exactly 0 the `LockSmith` update adds one tool for free
  (S 0058d130, `ai-player.md` §3.16); no other goods are created.

Outside the planner the original treats a computer slot worse than a human: in a free game its mines request and consume
food at every start-resources level, a human's need none on "high", and the tribe's bonus resources go to humans only
(`ai-player.md` §3.16; S 005be330, S 005be350) [known]. §13 holds the open decision.

A tester's mod (`AiImprovements` in the fork of Piotr-Wieczorek, not merged) reaches a much stronger computer player
with two profiles above the hard one. Its tasks that only change behaviour (no construction back-off, gold mines and
mints early, production limits for planks and tools, sacrifices ordered more often) are fair. Its two tasks that hand
out goods (logs, water, grain, tools, gold, coal, soldiers, coins) show where the original's planner runs dry: each gift
covers a chain the planner does not feed. That profile is the comparison of §11.

## 2. What fair means [decided]

- **No free goods**, with the one exception of §8.3 (a counted last resort).
- **Only what a player can do.** Every action of the planner is one a player command exists for: placing and destroying
  buildings, streets and flags, production on and off, the transport ranks, the distribution weights, pausing and
  continuing a building site, the military settings, sacrifices.
- **Deposits are known through geologists** (§7), not read from the map.

The planner reads what a player sees in the interface: stocks, the buildings' states and productivity, its own territory.
[TODO] What else the original's computer player reads that a player cannot (the enemies' military maps regardless of fog,
`ai-player.md` §3.16) belongs to the fighting, which this plan leaves alone (§10).

## 3. Goals [decided]

The planner pursues a list of goals in tiers. A goal arises from what is missing or from the map's situation and can be
completed; when a goal of a higher tier arises, the goals below it give way.

### 3.1 Kinds and life [plan]

- A **standing goal** holds a rate: construction goods, food per mine, tools, soldiers. It is never completed, only
  satisfied for now, and its target grows with what the goals above it consume.
- A **one-off goal** arises from a situation and ends: prospect this slope, reach that mountain, defend this border,
  replace a mine that ran dry, get tools back (§8.2).
- A goal arises from its trigger, is active while it has something to do, and ends satisfied or given up.
- **A blocked goal raises a goal for what blocks it** instead of waiting. "Tools" blocked by no known iron raises "find
  iron"; that one, blocked by no unprospected mountain inside the border, raises "expand to mountain".
- Goals are a named, open kind with their tiers in the profile's data, so another mod adds its own (an invasion by sea
  from navalcombatfix, for one).

### 3.2 Giving way [decided: a lower goal's construction is paused]

A goal that gives way places no new orders, and its building sites are **paused** with the player's command
(`core.game.pauseconstruction`, 0x20029). The pause is the original's `Construction::AbortAndReturnGoods` S 0055ed30
(`VillageSystem.PauseConstruction`) [known]: the site's requests are cleared, a package already on its way becomes a free
package, the delivered goods not yet built in go back onto the entrance flag until the flag is full for a good, the
builder is released, and what is built in stays. Continuing (`core.game.continueconstruction`, 0x2002a, S 0055eeb0) asks
again for what is neither built in nor lying on the site.

So a pause hands the goods over to the higher goal. It costs the carrying away and back and the builder's two walks,
which gives the rules [plan]:

- pause only a site that holds or requests a good the higher goal is short of;
- leave a site whose goods are nearly all built in: little would come back;
- a full entrance flag keeps the goods on the site, which the flag's stacks show beforehand;
- continue in tier order when the higher goal is satisfied or blocked, not all sites at once.

What the goals compete for is goods and tools, not attention: a goal that needs none of what a higher goal lacks goes on.

### 3.3 Staying calm [plan]

A goal wakes below its target and sleeps only some way above it, and a site stays paused or running for a minimum time.
Without both the planner pauses and continues the same sites every few seconds.

## 4. The economy's ladder [decided: the maintainer's opening]

| Tier | Goal | Satisfied when |
|---|---|---|
| 1 | A robust supply of the construction goods (planks or bricks): many woodcutters and foresters, about three sawmills | the construction goods arrive faster than the planned buildings will use them |
| 2 | Expand for resources and prospect | iron, coal and a source of food are known inside the border |
| 3 | Rudimentary food (fish is the easiest, then bread, then meat), iron and coal, steel, tools | the tool rate covers the workers the plan needs |
| 4 | Fast expansion, gold, soldiers, more food and mines | the soldier and coin rates meet the profile's targets |

- **Demand comes from the plan.** The supply of tier 1 is laid out for the buildings not yet placed: the planner forecasts
  the consumption of its own queue and does not wait for a measured deficit.
- **Tools are what the early game grows by.** Tier 3 exists to raise the tool rate, and what a tool is spent on is the
  early game's main choice (§8).
- **Military goods wait for the tools** (alcohol, kilts, weapons). They belong to the soldier goal alone, so they have no
  demand until tier 3 is met. A good with two uses takes its demand from the goals that are active: the Egyptians' milk is
  wanted by the soldier goal and by the cheese, and cheese is not needed for most things, so milk waits too.
- **The tribes' differences come from the recipes.** The food goal takes the shortest chain to "one food per mined good",
  which gives fish before bread before meat; a tribe whose steel needs no coal (the Egyptians) skips the coal mine and
  reaches its tools sooner. No tribe is named in the code, so a mod's tribe is planned the same way.
- The ladder is data of the AI profile: goals over good roles with target rates and tiers.

A near enemy is not an exception to the ladder: it raises a goal of its own in a higher tier (§3.1).

## 5. Flows [decided: watched and forecast; kept in the mod]

The planner watches each good's trend and forecasts what placing a building does to it.

- **Watched**, per good over a short window: produced, consumed, and how long consumers stood still waiting for it. A
  stock alone misleads: a stock at 0 is balanced or starving.
- **Forecast**: a building type's effect on the flows is its output, its inputs, one tool and its construction goods once,
  and the time until it works, scaled by the productivity the player's own buildings of the type reach. The planner takes
  the placement that helps the tightest deficit most without pushing another flow below its demand.
- The forecast corrects itself from what each building delivers: a woodcutter without trees or with a long road yields
  less than its type's average.
- A deposit that runs out shows as a falling trend that no change of consumers mends: the forecast takes the known block's
  remaining amount (§7).

The numbers are the mod's own state, saved and in the state hash like the rest of a computer player's. A mod reads the
stocks, the buildings' stock changes (`BuildingStockChanged`), deliveries (`ProductsDelivered`), unserved requests
(`OrderUnserved`) and the statistics' productivity per building [known: the names; TODO: that they suffice together, and
whether counting from events or sampling on the planner's own cadence is cheaper late in a match]. The statistics' own
production history is per 600 ticks and too coarse. [TODO] Whether a building that stands still names the input it lacks,
or the mod has to read it from the empty input stock.

## 6. What a goal does about a deficit [plan]

Cheapest first:

1. raise the good's transport rank (`core.game.transportpriorities`) or the receiving buildings' distribution weight
   (`core.game.distributionweight`): at once and free. The original's computer player plays every match on the tribe's
   default ranks [known: nothing under `src/Sadk.Simulation/AI` reads or writes `GoodPriorities`];
2. switch a competing consumer off (`core.game.toggleproduction`), pause a lower goal's sites (§3.2): at once;
3. place a producer: slow, and it costs a tool;
4. expand toward what is missing (a deposit, shore, room): the slowest.

## 7. What the planner knows of the ground [decided]

- The planner keeps the set of deposit cells it knows, empty at the start, and reads deposits through it alone.
- A geologist is the worker of a building (working mode `Scholar`, a search radius of 5 cells; sadk-resurrected
  `docs/sim/map-resources.md`) [known]. **One cycle reveals the whole connected block** of each resource type he found,
  as a player infers it from a few signs.
- A map cell holds one ground resource (an amount and a type; `map-format.md` §4.8) [known], and mountains hold different
  resources side by side: the fill runs over the cells of the found type and stops at another type's. A cycle at a seam
  that finds two types reveals two blocks.
- The planner tracks mountain cells, not mountains: known, dug and empty, or unprospected. While unprospected mountain
  lies inside the border and the chain lacks a resource, a geologist is worth placing; the hut is a candidate of the
  forecast like any building.
- **A hut whose radius holds no unprospected cell is destroyed** at once: its tool and half its cost come back (§8.2),
  so one tool prospects the whole border, hut after hut.

[TODO] The original's computer player reads resource maps that cover the whole map (`AiResourceSystem`, `ResourceMap`;
`ai-player.md` §3.16). Whether a mod can put its known set in front of that read, or core.game has to open it.

## 8. Tools [decided]

### 8.1 Reserve [plan]

The last tools go only to the chain that makes tools. Every profile keeps this rule, also the weakest (§9).

### 8.2 Get them back

When no tool has been made for a longer time (dry mines, for one) the planner destroys buildings to get their tools back
[decided]. A worker is made from a tool at a depot, and a settler who comes home to a depot gives his cost goods back
(`SettlerSpawn::OnSettlerEntered` S 00564eb0); a finished building refunds half its cost onto its flag with all of its
stocks (`Village_SpillBuildingGoodsOnRemoval` S 005594e0; `village-buildings.md` §3.5, §3.11) [known]. The worker has to
reach a depot, and what the flag's stacks cannot take is lost.

Which building goes first, by what it would still contribute [plan]:

| Building | Of no more use when | How sure | Destroyed |
|---|---|---|---|
| Geologist hut | no unprospected cell in its radius | certain | at once (§7) |
| Mine | its known block is used up | certain once the block is known | at once |
| Woodcutter, fisher, hunter | nothing left in reach | likely; a forester or regrowth can bring it back | in a tool shortage |
| A producer in surplus | its good is far above its target | a judgement | in a tool shortage, last |

### 8.3 The last resort [decided]

With no tool, no way to make one and nothing left worth destroying, the computer player is given one tool, as the
original gives one at a stock of 0. Every gift is counted per match [plan]: a strong profile ends a match with none, and
a profile that needs many is too weak to be called fair.

## 9. Difficulty [decided: delays and the forecast's window; plan: the rest]

A profile's level is a handful of numbers:

- **the delay between a goal's actions** [decided]: fair at every level, and what the original's profiles do with their
  periods and limits;
- **the forecast's window** [decided]: a short one makes the planner look less organised. It places one sawmill and then
  finds it needs a second, is surprised by a mine running dry, spends tools its next orders needed, and expands late;
- how many goals it works on at once;
- which of the free levers of §6 it uses (a weak one places producers and never touches ranks, weights or pauses);
- how far its estimates are off, drawn from the match's random generator so every machine draws the same.

## 10. What the mod stands on

- **Stays the original's**: the choice of the cell and the site, the streets, the expansion's mechanics, the military
  half. The fighting is fine and the last thing to look at: a poor economy is what makes it look bad [decided].
- **Replaced**: how needs are found and in what order they are served: the named piece `ai.buildOrder`
  (`IAiBuildOrder`), with tasks of the mod's own in the profile's task list (`[AiTask]`, `AiTaskNames`) for the goals, the
  levers, the geologists and the removals. The goals feed the original's need arrangement in the form it expects,
  the staffing test included.
- **Data**: profiles (`AiProfile` definitions) with the ladder and the numbers of §9; buildings and goods are found by
  their roles (`ai.buildingRole`, the good roles), never by a key's text.
- **core.game opens only where the mod hits a wall** [decided]: the flow numbers are the mod's. The one candidate known
  is the deposit read of §7.

## 11. Measuring [plan]

- **A diagnosis first**: the hard computer player headless on a few maps, with tools made, the tool stock and the
  buildings standing still by the good they lack, over time. It confirms the ladder's order or shows a choke this plan
  does not name.
- **An arena**: computer against computer over a set of maps and seeds on the headless world runner, with the win rate
  and the economy's curves (tools, soldiers, coins, territory at 10, 20 and 30 minutes) and the gifts of §8.3.
- **The first number**: tools made by tick 45,000, where the original's Bavarian and Scottish computer players reach 12 to 16
  (`ai-player.md` §9.1). The tester's profile with its gifts is the mark to reach without them.
- With the arena the profile's numbers are tuned by a simple search over runs, not by hand.

## 12. The order of work [plan]

1. The diagnosis and the arena.
2. The goals with tiers 1 to 3 of the ladder, the flows and the levers, measured on the tool number.
3. The geologists' knowledge, the removals of §8.2 and expansion with a purpose.
4. Tier 4, the profiles' levels, tuning by search.

## 13. Open

- Whose mod it is: a shipped mod of this repository, or the tester's with this plan and the openings he needs.
- Whether the computer player's mines keep their food rule and the bonus resources stay a human's (§1): making them
  equal is a change of core.game or a match setting.
- The [TODO] checks of §2, §5 and §7.
