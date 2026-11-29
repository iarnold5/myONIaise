# Move It - Interior Design Simplified

An experimental Oxygen Not Included mod for relocating a rectangular selection on one asteroid. The project references the installed game's assemblies for compilation and writes its output under this folder.

## Build

Run from the repository root with the .NET SDK. Set `OniManaged` to the managed directory of your local ONI installation.

```powershell
dotnet build MoveIt -c Release -p:OniManaged="path/to/OxygenNotIncluded_Data/Managed"
```

The local mod consists of `MoveIt.dll`, `mod.yaml`, and `mod_info.yaml` in `bin/Release/netstandard2.1`. When ready to test, copy those three files into a new `MoveIt` folder under the ONI user data directory's `mods/Local` folder. Enable it from ONI's Mods menu and test on a disposable save.

## Controls

Design mode is for moving prebuilt sections into a live colony while it is paused. After a paste, the colony stays paused so you can move another section or inspect the result before leaving design mode.

1. Click **Move It** in the bottom-right HUD or press **Ctrl+Shift+M**. The game pauses and the selection toolbar opens.
2. Drag to select. Hold **Shift** to add or **Alt** to remove. Modifier-clicking a building edits its whole footprint.
3. Click **Place** or press **Caps Lock** to switch between selection and placement. Move the outline and click the world to paste. Right-click, press **Esc**, or use **Exit** to cancel.
4. To move one supported building directly, click **Move It** on its item card.
5. Use **Undo** or **Ctrl+Z** right after a move in the same paused session. Undo also restores overwritten buildings and their dropped storage contents, and removes their deconstruction refunds. Undo checks that the drops are still available. Some live building state and packets from overwritten conduits may reset. Starting another selection, switching tools, or resuming the game clears Undo.

Duplicants and critters stay in place. Select through them to capture buildings and utilities. Move It protects their supporting terrain and blocks solid placement that would entomb them.

Use **Mods → Move It → Options** to rebind both shortcuts or set selection modifiers. The default maximum selection is 256 tiles, including expanded building footprints. Options offers 64, 128, 256, 512 and 1,024 tiles. This test build applies no material loss and requires no construction stockpile.

## Prototype coverage

Selection expands to complete building footprints across grid layers. Ordinary deconstructable buildings with valid construction materials qualify, including batteries, ration boxes, manual generators, tiles, walls, and ladders. Battery charge and stored inventory are carried across. Placement is centered on the selection footprint. An area move carries simulation cells with their element, mass, temperature and germs. Displaced natural matter is moved to the corresponding vacated cells. Destination liquids stay in place where the incoming cell is air or vacuum. Storage and supported conduit contents are transferred using ONI's storage and conduit APIs. Single-building moves keep compatible background layers and floor debris. An area paste replaces supported destination buildings with footprints fully inside the paste. A move can overlap its source, including a one-tile shift. Replaced destination buildings drop their stored items and use the normal deconstruction refund. World-unique structures, the Printing Pod, geysers, vents and volcanoes are excluded from relocation. Special relocation and its 10% stockpile fee require a separate path that preserves the world object and its state. Area selection skips immovable objects and protects their footprint and supporting terrain. Wires and pipes in those cells can still move independently. Living occupants and unsupported objects can block destination overwrites. Natural solids move as simulation cells, except protected terrain and neutronium. Supported utility segments carry their original directional connection masks, including deliberately missing connections. ONI registers those masks at the new cells. Existing neighboring segments keep their connection settings. Assignments, priority, storage filters, battery charge, hit points, and serialized fabrication orders are carried across. Building-specific runtime state can reset. Overlapping moves rebuild after clearing the source footprint, so settings that depend on the live source object can also reset.

## Verification

The Release build targets ONI build 764961 or later. The build was checked against the local ONI assemblies. Verify the native controls, ghost position, replacement, and storage and conduit transfers on a disposable colony before using the mod on a main save.

## Credits and thanks

Move It got a head start because other ONI modders spent countless hours figuring out how the game works and shared what they learned. I have a lot of admiration for the care that went into these projects. Thank you for giving a new mod something solid to build on. You're the real OGs of ONI modding.

- **Artorp (Carl), Planning Tool.** Your toolbar and grid integration showed me what it looks like when a custom tool feels at home in ONI. Thank you for making that work available to learn from. [Planning Tool source](https://github.com/Artorp/PlanningTool/)
- **Mayall0513 and the original Blueprints contributors.** Your work on building offsets, materials, orientation, and utility connections gave Move It a head start on understanding what it takes to capture a room. Thank you for making the details easy to study. [Blueprints source](https://github.com/Mayall0513/oni-mods/tree/master/Blueprints)
- **Sgt-Imalas and the Blueprints Expanded contributors.** Seeing your mod recreate intricate builds from share strings pushed me to pay attention to the wires and pipes that make a room work. Thank you for carrying the blueprint idea so far. [Sgt-Imalas's ONI mods](https://github.com/Sgt-Imalas/Sgt_Imalas-Oni-Mods)
- **The Blueprint Not Included team.** Thank you for making blueprints easy to inspect and share. Your web editor and importer let me trace a real room from a clipboard string back to individual buildings. [Blueprint Not Included source](https://github.com/blueprintnotincluded/blueprintnotincluded)
- **ttdlyu and the Movable Features contributors.** Your dedicated Printing Pod and geyser handlers showed me how much care moving world features takes. I appreciate being able to study that work as Move It explores those features. [Movable Features source](https://github.com/ttdlyu/oni_mods/tree/main/MovableFeatures)
- **Kirsty, Moveable Printing Pods.** Thank you for tackling the Printing Pod and Mini-Pod through deconstruction and rebuilding. Your Workshop listing gave me a second approach to compare when thinking about how players could move a pod. [Moveable Printing Pods on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=2859877461)
