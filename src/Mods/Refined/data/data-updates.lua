-- The refined mode's data fixes of the original's simulation bugs (docs/remake/mods.md §9.4), written as a property mod is:
-- core.game's records by the globals of the original's property scripts, the remake's own properties functions where the
-- original's cannot say it.

-- "Segen fruchtbarer Felder" (sacrifice name "nilflood"): the original doubles only the literal good corn 0x17626a03
-- (GetEntryWithModifiers S 00661c50 -> ApplyAmountDoubling S 00663450; quests-sacrifices-stats.md §3.2.5), so the Egyptians'
-- variant costs its goods and changes nothing: their farms make egyptCorn. Each blessing names the grain of its tribe.
properties.sf_addDoubledGood(sacrifice_nilflood, corn)
properties.sf_addDoubledGood(sacrifice_nilfloodEgypt, egyptCorn)
