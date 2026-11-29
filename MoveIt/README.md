# Move It - Interior Design Simplified

An experimental Oxygen Not Included mod for relocating a rectangular selection on one asteroid. The project references the installed game's assemblies for compilation and writes its output under this folder.

## Build

Run the following from the workspace root. The default assembly path matches the Steam installation on this machine. For another installation, pass `-p:OniManaged="path/to/OxygenNotIncluded_Data/Managed"`.

```powershell
dotnet build MoveIt -c Release
```

The local mod consists of `MoveIt.dll`, `mod.yaml`, and `mod_info.yaml` in `bin/Release/netstandard2.1`. When ready to test, copy those three files into a new `MoveIt` folder under the ONI user data directory's `mods/Local` folder. Enable it from ONI's Mods menu and test on a disposable save.

## Controls

1. Click **Move It** near the upper-right of the colony screen. ONI pauses.
2. Drag across the map to capture a rectangle. Include every cell of any building you select.
3. Move the preview. The pointer marks the lower-left cell of the destination. Blue indicates a possible placement and red indicates a blocked placement.
4. Click to paste. Right-click, press Esc, or click **Cancel Move It** to leave design mode.

## Prototype coverage

Natural solid tiles, liquids, and a limited set of constructed tiles, ladders, poles, backwalls, and furniture are eligible. The destination must be clear, revealed, on the same asteroid, and outside the source rectangle. Moves retain 80% of supported material mass. For relocated buildings, the loss also applies to material recovered when the building is later deconstructed.

The preview shows occupied cells. Building components are initialized from their prefab defaults, so instance-specific settings such as bed assignments can reset. Atmosphere is preserved where displaced by moved terrain. Unsupported buildings, machinery, utility networks, living entities, and debris are outside this version's relocation support. A selection containing unsupported objects detected in the grid is rejected.

## Verification

The Release build was compiled against the local Steam installation. Gameplay, save/load, and DLC compatibility require in-game verification. A first playtest should cover canceling from both pause states, partial-footprint rejection, invalid destination rejection, moving tiles and furniture, moving terrain and liquid, and dismantling a moved building after saving and reloading.
