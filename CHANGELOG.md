# Changelog / 更新记录

## v0.2.4

Current experimental public version, tested locally by the user. The binary is unchanged from the initial public release.

- Whole-inventory transfer between compatible custom reservoirs, with mass/capacity/element checks.
- Preserves single-element storage and normal buffer-only transfer.
- New network ports default to custom infinite reservoirs first; native-server priority and explicit target selection remain available.
- Prevents mixed-element manual ingress and shows the locked element.
- Virtual inventory accounting and network display integration.
- Normal deconstruction protection for nonempty reservoirs.
- Independent MIT-licensed implementation; StorageNetwork is required, the original infinite reservoir mod is inspiration only.

Back up saves; empty and dismantle the custom reservoirs before disabling or downgrading. Forced deletion is outside the normal deconstruction protection. Compatibility across all DLCs, builds and other mods is not guaranteed.
