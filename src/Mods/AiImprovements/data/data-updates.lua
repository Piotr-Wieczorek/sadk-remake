-- ai-strong-plus: changes the original's own profiles through the original's properties.* API (no base file is edited).

---------------- Strong ----------------
local s = ai_strong
properties.ai_setStartFrameProducerCount(s, 4)   -- 4 sawmills wanted (needs foresters to sustain; see src/)
properties.ai_setMaximumSmithies        (s, 255) -- effectively unlimited
properties.ai_setMaximumMints           (s, 255)

properties.ai_setAttackLimiterAttackCount       (s, 255)
properties.ai_setAttackLimiterAttackCountRandom (s, 0)
properties.ai_setAttackLimiterDelay             (s, 1)   -- cooldown of 1 tick
properties.ai_setAttackLimiterDelayRandom       (s, 0)

properties.ai_setRetreatChance            (s, 100)  -- aborts a failed attack always
properties.ai_setDestroyLostBuildingChance(s, 100)  -- never leaves a lost building to the enemy

---------------- Weak ----------------
properties.ai_setRetreatChance            (ai_weak, 0)
properties.ai_setDestroyLostBuildingChance(ai_weak, 0)
