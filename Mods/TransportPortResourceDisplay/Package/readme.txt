Transport Port Resource Display
Version 0.3.17 (stable icon-bound alignment)
Captain of Industry 0.7.3

This test build retains the in-game-confirmed 0.3.9 network and resource-resolution behavior. It fixes detection of an empty Option<MultiIconSpec> and calculates icon height from renderer-local bounds, avoiding stale world-space bounds when pooled icons are reused. The mod resource/warning icon is placed 1.8 units outward from the port in every port direction (twice the native 0.9 arrow offset). For horizontal ports, the bottom of the icon's rendered geometry is aligned to the native arrow height using the prefab's renderer bounds.

Native arrows, native port highlights, and connector/balancer visuals are not intentionally modified. The positioning change is isolated and requires in-game verification.

Target version: Captain of Industry 0.7.3.
Legacy installation: copy the complete TransportPortResourceDisplay folder
(including 0Harmony.dll) into the game's Mods folder.
