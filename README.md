# Transport Port Resource Display

A Captain of Industry 0.7.3 mod that displays the resolved resource icon or warning on supported transport ports.

## Status

- **0.3.4**: connector and distributor exclusion was confirmed working in-game by the maintainer.
- **0.3.5**: experimental positioning change. It moves only mod-provided resource/warning icons beyond the native port arrow. The source has not yet been compiled or tested in-game; do not treat this version as a verified release.

## Build

The project targets .NET Framework 4.8 and references the game's managed assemblies. Those assemblies are not included in this public repository.

Build on a machine that has legally obtained the Captain of Industry 0.7.3 managed assemblies:

```bash
dotnet build Mods/TransportPortResourceDisplay/Source/TransportPortResourceDisplay.csproj -c Release -p:ManagedDir="/path/to/COI/Managed"
```

The `ManagedDir` directory must contain at least `Mafi.dll`, `Mafi.Core.dll`, `Mafi.Base.dll`, `Mafi.Unity.dll`, `Mafi.UnityCore.dll`, and `UnityEngine.CoreModule.dll`.

## Install

Copy the complete `TransportPortResourceDisplay` package folder, including `0Harmony.dll`, into the game's `Mods` directory. A ready-to-install ZIP is published under GitHub Releases only after a successful build and validation.

## Important

- Game DLLs and other proprietary game files are intentionally not stored in this repository.
- A successful compile does not establish correct in-game behavior. Each change to native port rendering must be tested in Captain of Industry 0.7.3.
- Native port arrows and native behavior must remain unchanged.
