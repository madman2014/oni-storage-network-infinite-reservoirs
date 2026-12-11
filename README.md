# StorageNetwork Infinite Reservoir Extension (v0.2.7)

非官方独立兼容扩展 / Unofficial compatibility add-on for Oxygen Not Included.

## Features / 功能
- Single-element virtual liquid/gas inventory, up to 10^12 kg per reservoir; native buffer 8192–16384 kg.
- Native pipes and StorageNetwork input/output, total-inventory UI, configurable server preference (custom infinite reservoir first for new ports).
- Whole-inventory transfer between compatible custom reservoirs and from native network fluid servers into custom reservoirs, selecting one element at a time; normal deconstruction protection; persistent inventory.

- Restore native refrigerator, storage bin and smart storage bin filter copying. Bounded refill avoids native merge double-debit and recursive creation.

## Requirements / 依赖
- Oxygen Not Included build 764025 or later (later builds not guaranteed).
- [StorageNetwork](https://steamcommunity.com/sharedfiles/filedetails/?id=3732422991), development baseline 1.2.7. Install independently and enable first.
- [Infinite Capacity Reservoir V2.0](https://steamcommunity.com/sharedfiles/filedetails/?id=3228435563) is inspiration, not a dependency.

## Steam Workshop / 创意工坊
[Subscribe to v0.2.7](https://steamcommunity.com/sharedfiles/filedetails/?id=3854043561). StorageNetwork is marked as a required item.

## Installation / 安装
Copy the three files in `mod/` into a single folder under `Documents/Klei/OxygenNotIncluded/mods/Local/ReservoirIntegration`, then enable in the game. Do not enable a duplicate Workshop copy simultaneously.

## Build
Source in `src/`. Compile against your own locally installed game assemblies and StorageNetwork DLL; do not redistribute these dependencies. See build.ps1. The included binary is the locally tested v0.2.7 build.

## Credits / 致谢
Thanks to pronoses (Infinite Capacity Reservoir V2.0) for the design inspiration and the StorageNetwork author (妲己把茶倒你的嘴里) for the original network mod. This is an independently written Harmony add-on, not a fork or redistribution of either project. No third-party binaries or assets included. No affiliation or endorsement claimed.

## Safety / 注意
Experimental. Back up saves. Empty and dismantle custom reservoirs before uninstalling or downgrading. No automatic migration. Sandbox/forced deletion is not protected. Different germs on the same element are handled using game-style competition; extreme disease counts can limit refill. Transfers may refuse incompatible elements, invalid states or precision/capacity limits. Not exhaustively tested across DLCs, platforms and mod combinations.

## Rights
Third-party names and interfaces belong to their respective owners. No license to redistribute third-party code or assets is granted. The independently authored code is released under the [MIT License](LICENSE). See [third-party rights and acknowledgments](THIRD_PARTY_NOTICES.md) for the exact scope. Klei and the original mod authors retain all their respective rights. The mod is distributed free of charge.
