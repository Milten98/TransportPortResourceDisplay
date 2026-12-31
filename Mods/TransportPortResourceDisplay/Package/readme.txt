Transport Port Resource Display
Version 0.3.7
Captain of Industry 0.7.3

Shows the resolved resource icon after the game's native I/O port arrow
for resource transport networks: conveyors, pipes, molten channels, shafts,
transport lifts and sorters. Resource analysis traverses connectors and
balancers to read resources from connected endpoints, while their own ports
retain native icons, arrows and highlights without mod replacement.

The 0.3.5 positioning change is experimental. Version 0.3.7 also restores native highlight specs when a port-highlight request ends or changes mode, and applies resource icons when the native mode already supplies an icon spec.
Native port arrows and native port behavior must remain unchanged.

Target version: Captain of Industry 0.7.3.
Legacy installation: copy the complete TransportPortResourceDisplay folder
(including 0Harmony.dll) into the game's Mods folder.