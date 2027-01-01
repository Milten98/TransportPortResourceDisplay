Transport Port Resource Display
Version 0.3.21 (port-scoped tracking and camera-stable positioning)
Captain of Industry 0.7.3

This build retains the in-game-confirmed 0.3.9 network and resource-resolution behavior. It identifies mod-created icons by the exact IoPort whose highlight spec received the injected icon, not by a shared prefab path. The icon's pivot-to-bottom correction is measured once when created and cached, so camera-driven billboard rotation cannot change its position on later renderer updates.

Native arrows, native port highlights, and connector/balancer visuals are not intentionally modified. The positioning change is isolated and requires in-game verification.

Target version: Captain of Industry 0.7.3.
Legacy installation: copy the complete TransportPortResourceDisplay folder
(including 0Harmony.dll) into the game's Mods folder.
