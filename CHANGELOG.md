# Changelog / 更新记录

## v0.2.7

Locally tested, including save reload. Experimental public release.
- Fix recursive buffer refill when native fluid storage merges into an existing chunk; bounded partial refill for extreme germ counts, reuse existing chunks, and roll back confirmed creation mismatches.
- Pause affected buffer exchange and report a warning on unexpected exchange failure. Do not debit the returned object's total mass as a new addition.
- Same-element mixed germs follow game-style competition, with widened virtual count arithmetic. Different elements remain isolated.
- Direct whole-inventory transfer of the selected fluid from native StorageNetwork gas/liquid servers into compatible infinite reservoirs, bypassing the physical buffer limit.
- Restore filter copy settings for vanilla refrigerators, storage bins and smart storage bins.
- Recover overfull buffers using eligible large chunks. Serialized fields unchanged from v0.2.4.
- User in-game tests and save reload passed; offline mock tests: 20 buffer assertions and 50 whole-transfer assertions. Not exhaustive across game builds or mod combinations.

## v0.2.6 / v0.2.5 (local test builds)

Introduced the copy-settings repair, native-server whole transfers and germ competition. Superseded by v0.2.7; v0.2.6 had a refill accounting bug and should not be distributed.

## v0.2.4

Previous experimental public version, tested locally by the user. The binary is unchanged from the initial public release.

- Whole-inventory transfer between compatible custom reservoirs, with mass/capacity/element checks.
- Preserves single-element storage and normal buffer-only transfer.
- New network ports default to custom infinite reservoirs first; native-server priority and explicit target selection remain available.
- Prevents mixed-element manual ingress and shows the locked element.
- Virtual inventory accounting and network display integration.
- Normal deconstruction protection for nonempty reservoirs.
- Independent MIT-licensed implementation; StorageNetwork is required, the original infinite reservoir mod is inspiration only.

Back up saves; empty and dismantle the custom reservoirs before disabling or downgrading. Forced deletion is outside the normal deconstruction protection. Compatibility across all DLCs, builds and other mods is not guaranteed.
