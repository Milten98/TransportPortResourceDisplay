# Transport Port Resource Display

A Captain of Industry 0.7.3 mod that displays the resolved resource icon or warning on supported transport ports.

## Status

- **0.3.4**: connector and distributor exclusion was confirmed working in-game by the maintainer.
- **0.3.5**: experimental positioning change. It moves only mod-provided resource/warning icons beyond the native port arrow.
- **0.3.6**: traverse connectors and balancers as transparent network-routing entities so resource inference can pass through them, while their native port visuals remain untouched.
- **0.3.7**: fix native highlight request lifecycle: apply resource icons when the game already provides an icon spec, and restore native specs when the highlight request ends or changes mode. This change requires in-game verification.

## Build

The project targets .NET Framework 4.8 and references the game's managed assemblies. Those assemblies are intentionally not included in this public repository.

Automated builds retrieve the reference archive from the maintainer's private `COIModsProject` repository using a read-only GitHub Actions secret. See [BUILDING.md](BUILDING.md) for the one-time setup.

For a local build on a machine that has legally obtained the Captain of Industry 0.7.3 managed assemblies:

```bash
dotnet build Mods/TransportPortResourceDisplay/Source/TransportPortResourceDisplay.csproj -c Release -p:ManagedDir="/path/to/COI/Managed"
```

The `ManagedDir` directory must contain `Mafi.dll`, `Mafi.Core.dll`, `Mafi.Base.dll`, `Mafi.Unity.dll`, `Mafi.UnityCore.dll`, and `UnityEngine.CoreModule.dll`.

## Install

Copy the complete `TransportPortResourceDisplay` package folder, including `0Harmony.dll`, into the game's `Mods` directory. A ready-to-install ZIP will be published under GitHub Releases only after a successful build.

## Important

- Game DLLs and other proprietary game files are not stored in this repository.
- A successful compile does not establish correct in-game behavior. Each change to native port rendering must be tested in Captain of Industry 0.7.3.
- Native port arrows and native behavior must remain unchanged.
