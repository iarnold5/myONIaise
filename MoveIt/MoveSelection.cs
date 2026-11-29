using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MoveIt
{
    internal sealed class MoveSelection
    {

        internal static int MaxCells => ShortcutOptions.MaxCells;

        internal RectInt Area { get; }
        private readonly int world;
        private readonly bool itemOnly;
        private readonly HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> preservedTerrain = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> occupiedFloors = new HashSet<Vector2Int>();
        private Dictionary<Vector2Int, CellMatter> undoTerrain;
        // These snapshots survive only until DesignMode drops the last paused undo.
        private List<ReplacedBuilding> undoBuildings;
        internal Vector2Int ReverseOffset { get; private set; }
        private readonly HashSet<Vector2Int> movingMatter = new HashSet<Vector2Int>();
        internal static bool Supports(BuildingComplete building) =>
            building != null && building.Def != null && building.Def.BuildingComplete != null &&
            !building.Def.OnePerWorld && building.GetComponent<Telepad>() == null &&
            building.GetComponent<Geyser>() == null && BuildingMove.CanCapture(building);

        internal Vector2Int DestinationOrigin(Vector2Int cursor) =>
            cursor - new Vector2Int(Area.width / 2, Area.height / 2);
        private readonly List<BuildingMove> buildings = new List<BuildingMove>();
        private readonly List<TerrainMove> terrain = new List<TerrainMove>();
        private readonly HashSet<Pickupable> looseItems = new HashSet<Pickupable>();

        private MoveSelection(RectInt area, int world, bool itemOnly)
        {
            Area = area;
            this.itemOnly = itemOnly;
            this.world = world;
        }

        internal static Vector2Int Position(int cell)
        {
            Grid.CellToXY(cell, out int x, out int y);
            return new Vector2Int(x, y);
        }

        internal static IEnumerable<BuildingComplete> BuildingsAt(Vector2Int position, int world)
        {
            if (TryCell(position, world, out int cell))
                foreach (var obj in ObjectsAt(cell))
                {
                    var building = obj.GetComponent<BuildingComplete>();
                    if (building != null)
                        yield return building;
                }
        }

        internal static bool TryCapture(HashSet<Vector2Int> sourceCells, int world,
            out MoveSelection selection, out string reason, BuildingComplete only = null)
        {
            selection = null;
            if (sourceCells.Count == 0 || sourceCells.Count > MaxCells)
            {
                reason = $"Select between 1 and {MaxCells:N0} cells.";
                return false;
            }

            int x = sourceCells.Min(p => p.x), y = sourceCells.Min(p => p.y);
            var area = new RectInt(x, y, sourceCells.Max(p => p.x) - x + 1, sourceCells.Max(p => p.y) - y + 1);
            var candidate = new MoveSelection(area, world, only != null);
            // Identify protected objects before taking any snapshots. Protect
            // their footprint and support row, independent of utility layers.
            if (only == null)
                foreach (var position in sourceCells)
                {
                    if (!TryCell(position, world, out int cell))
                        continue;
                    if (Grid.Element[cell].id == SimHashes.Unobtanium)
                        candidate.preservedTerrain.Add(position);
                    if (PickupablesAt(cell).Any(IsLiving))
                        candidate.occupiedFloors.Add(position + Vector2Int.down);
                    foreach (var obj in ObjectsAt(cell))
                    {
                        var building = obj.GetComponent<BuildingComplete>();
                        if (Supports(building))
                            continue;
                        candidate.Protect(position);
                        var footprint = obj.GetComponent<Building>()?.PlacementCells;
                        if (footprint != null)
                            foreach (int occupied in footprint)
                                if (Grid.IsValidCell(occupied))
                                    candidate.Protect(Position(occupied));
                    }
                }

            var seen = new HashSet<BuildingComplete>();
            foreach (var position in sourceCells)
            {
                if (!TryCell(position, world, out int cell))
                {
                    reason = "Select revealed cells on the active asteroid.";
                    return false;
                }

                if (only == null)
                {
                    foreach (var pickup in PickupablesAt(cell))
                    {
                        if (!IsLiving(pickup) && !pickup.GetComponent<KPrefabID>().HasTag(GameTags.Stored))
                            candidate.looseItems.Add(pickup);
                    }
                }

                bool buildingTile = only != null;
                foreach (var obj in ObjectsAt(cell))
                {
                    var building = obj.GetComponent<BuildingComplete>();
                    if (only != null && building != only)
                        continue;
                    if (!Supports(building) || !seen.Add(building))
                        continue;

                    var footprint = building.PlacementCells;
                    if (footprint == null || footprint.Length == 0 ||
                        footprint.Any(occupied => !Grid.IsValidCell(occupied) || !sourceCells.Contains(Position(occupied))))
                        continue;

                    if (only == null && !IsUtilityLayer(building.Def.ObjectLayer) &&
                        footprint.Any(occupied => candidate.preservedTerrain.Contains(Position(occupied))))
                        continue;

                    if (only == null && building.GetComponent<SimCellOccupier>()?.doReplaceElement == true &&
                        footprint.Any(occupied => candidate.occupiedFloors.Contains(Position(occupied))))
                        continue;

                    if (!BuildingMove.TryCapture(building, out var movement))
                        continue;

                    candidate.cells.UnionWith(footprint.Select(Position));
                    if (only == null && movement.OccupiesMatter)
                        candidate.movingMatter.UnionWith(footprint.Select(Position));
                    candidate.buildings.Add(movement);
                }

                // An occupier owns its sim cell even when its building stays.
                // A protected layer never triggers a source vacuum write.
                buildingTile |= BuildingsAt(position, world)
                    .Any(building => building.GetComponent<SimCellOccupier>()?.doReplaceElement == true);
                if (!buildingTile && !candidate.preservedTerrain.Contains(position) &&
                    !(candidate.occupiedFloors.Contains(position) && Grid.Solid[cell]))
                {
                    candidate.terrain.Add(new TerrainMove(position, CellMatter.Read(cell)));
                    candidate.movingMatter.Add(position);
                    candidate.cells.Add(position);
                }
            }

            if (candidate.buildings.Count == 0 && candidate.terrain.Count == 0)
            {
                reason = "Select buildings, natural tiles or liquids.";
                return false;
            }

            // A foundation must be installed before a floor-mounted object can
            // run ONI's normal placement and spawn logic at the destination.
            candidate.buildings.Sort((left, right) => right.Def.IsFoundation.CompareTo(left.Def.IsFoundation));

            selection = candidate;
            reason = null;
            return true;
        }

        internal bool ValidateDestination(Vector2Int origin, out string reason) =>
            ValidateDestination(origin, out _, out reason);

        private bool ValidateDestination(Vector2Int origin,
            out HashSet<BuildingComplete> replacements, out string reason)
        {
            replacements = new HashSet<BuildingComplete>();
            var offset = origin - Area.position;
            if (offset == Vector2Int.zero)
            {
                reason = "Move the selection away from its original position.";
                return false;
            }

            var targets = new HashSet<Vector2Int>(cells.Select(cell => cell + offset));
            var sources = new HashSet<BuildingComplete>(buildings.Select(item => item.Source));
            var solidTargets = new HashSet<Vector2Int>(terrain.Where(tile => tile.Matter.IsSolid)
                .Select(tile => tile.Position + offset));
            solidTargets.UnionWith(buildings.Where(item => item.OccupiesMatter)
                .SelectMany(item => item.Cells).Select(cell => Position(cell) + offset));
            foreach (var position in targets)
            {
                if (!TryCell(position, world, out int cell) || Grid.Element[cell].id == SimHashes.Unobtanium)
                {
                    reason = "Keep the destination on revealed, movable cells of this asteroid.";
                    return false;
                }

                if (solidTargets.Contains(position) && PickupablesAt(cell).Any(IsLiving))
                {
                    reason = "Move living occupants out of the destination first.";
                    return false;
                }

                var sourceCell = position - offset;
                bool replacesMatter = movingMatter.Contains(sourceCell);
                if (replacesMatter && !solidTargets.Contains(position) && Grid.Solid[cell] &&
                    PickupablesAt(Grid.CellAbove(cell)).Any(IsLiving))
                {
                    reason = "Placement would remove the floor under a living occupant.";
                    return false;
                }

                if (replacesMatter && (preservedTerrain.Contains(position) ||
                    BuildingsAt(position + Vector2Int.up, world).Any(building => !Supports(building))))
                {
                    reason = "The destination overlaps terrain supporting an immovable object.";
                    return false;
                }

                foreach (var obj in ObjectsAt(cell))
                {
                    var existing = obj.GetComponent<BuildingComplete>();
                    if (existing != null && sources.Contains(existing))
                        continue;

                    bool ownsTerrain = existing != null &&
                        existing.GetComponent<SimCellOccupier>()?.doReplaceElement == true;
                    bool wouldEntomb = solidTargets.Contains(position) &&
                        (existing == null || !IsUtilityLayer(existing.Def.ObjectLayer));
                    if (!wouldEntomb && !(replacesMatter && ownsTerrain) &&
                        !ConflictsAtCell(obj, existing, cell, sourceCell))
                        continue;

                    string name = existing != null ? existing.GetProperName() : obj.GetProperName();
                    if (existing == null || !Supports(existing))
                    {
                        reason = $"Destination blocked by {name}.";
                        return false;
                    }
                    if (existing.PlacementCells == null ||
                        existing.PlacementCells.Any(occupied => !targets.Contains(Position(occupied))))
                    {
                        reason = $"Destination overlaps only part of {name}.";
                        return false;
                    }
                    var cut = existing.GetComponent<Deconstructable>();
                    if (cut == null || cut.HasBeenDestroyed)
                    {
                        reason = "A destination building cannot be replaced.";
                        return false;
                    }
                    replacements.Add(existing);
                }
            }

            foreach (var item in buildings)
            {
                if (!item.IsAvailable)
                {
                    reason = "A source building changed. Cancel and reselect.";
                    return false;
                }

                // Native placement sees the current floor and layers. Check
                // projected support separately when the incoming area supplies it.
                if (!HasProjectedFloor(item, offset))
                {
                    reason = "A building needs a floor at its destination.";
                    return false;
                }

                bool supportedByPaste = item.HasTranslatedFloor(buildings, offset) && !itemOnly;
                bool rewritesTerrain = !itemOnly && item.Cells.Any(cell =>
                {
                    var destination = Position(cell) + offset;
                    return Grid.Solid[Grid.XYToCell(destination.x, destination.y)];
                });
                bool overlapsSource = item.Cells.Any(cell =>
                    BuildingsAt(Position(cell) + offset, world).Any(sources.Contains));
                if (!overlapsSource && replacements.Count == 0 && !rewritesTerrain &&
                    !supportedByPaste && !item.CanPlace(offset, out reason))
                    return false;
                if (itemOnly && item.Cells.Any(cell =>
                {
                    var destination = Position(cell) + offset;
                    return Grid.Solid[Grid.XYToCell(destination.x, destination.y)];
                }))
                {
                    reason = "This building needs clear space above the floor.";
                    return false;
                }
            }

            reason = null;
            return true;
        }

        private void Protect(Vector2Int position)
        {
            preservedTerrain.Add(position);
            preservedTerrain.Add(position + Vector2Int.down);
        }

        private static bool IsUtilityLayer(ObjectLayer layer) =>
            layer == ObjectLayer.Wire || layer == ObjectLayer.WireTile ||
            layer == ObjectLayer.LogicWire || layer == ObjectLayer.LogicWireTile ||
            layer == ObjectLayer.GasConduit || layer == ObjectLayer.GasConduitTile ||
            layer == ObjectLayer.LiquidConduit || layer == ObjectLayer.LiquidConduitTile ||
            layer == ObjectLayer.SolidConduit || layer == ObjectLayer.SolidConduitTile;

        private bool ConflictsAtCell(GameObject obj, BuildingComplete existing, int cell, Vector2Int sourceCell)
        {
            // For a utility-only move, preserve non-building map features
            // and buildings on other layers at the destination.
            return buildings.Any(item => item.Cells.Any(occupied => Position(occupied) == sourceCell) &&
                (Grid.Objects[cell, (int)item.Def.ObjectLayer] == obj ||
                 (existing != null && item.Def.IsFoundation && existing.Def.IsFoundation)));
        }

        private bool HasProjectedFloor(BuildingMove item, Vector2Int offset)
        {
            if (item.Def.BuildLocationRule != BuildLocationRule.OnFloor)
                return true;

            foreach (int cell in item.Cells)
            {
                var below = Position(cell) + Vector2Int.down;
                if (item.Cells.Any(inside => Position(inside) == below))
                    continue;

                var destination = below + offset;
                if (!TryCell(destination, world, out int destinationCell))
                    return false;

                if (movingMatter.Contains(below))
                {
                    if (!buildings.Any(floor => floor.OccupiesMatter && floor.Cells.Any(c => Position(c) == below)) &&
                        !terrain.Any(tile => tile.Position == below && tile.Matter.IsSolid))
                        return false;
                }
                else if (!Grid.Solid[destinationCell] || movingMatter.Contains(destination))
                    return false;
            }
            return true;
        }

        internal IEnumerable<string> Paste(Vector2Int origin, System.Action<MoveSelection> recordUndo = null)
        {
            if (!ValidateDestination(origin, out var replacements, out var reason))
            {
                yield return reason;
                yield break;
            }

            if (undoTerrain != null && replacements.Count > 0)
            {
                yield return "Undo blocked by a building in the original location.";
                yield break;
            }

            if (undoBuildings?.Any(item => !item.CanRestore()) == true)
            {
                yield return "Undo is blocked because recovered items or materials changed.";
                yield break;
            }

            var offset = origin - Area.position;
            const float retained = 1f;
            var staged = new List<GameObject>();
            var restoring = new List<GameObject>();
            try
            {
                // Prepare inactive copies before touching either footprint.
                // Spawn after clearing destination layers so native registration
                // has exclusive ownership of each incoming building slot.
                foreach (var item in buildings)
                    item.Prepare(offset, staged, retained);
                if (undoBuildings != null)
                    foreach (var item in undoBuildings)
                        item.Move.Prepare(Vector2Int.zero, restoring, retained);
            }
            catch
            {
                foreach (var clone in staged.Concat(restoring))
                    Util.KDestroyGameObject(clone);
                throw;
            }

            var constructedSource = new HashSet<Vector2Int>(buildings.Where(item => item.OccupiesMatter)
                .SelectMany(item => item.Cells).Select(Position));
            var destinationMatter = new HashSet<Vector2Int>(movingMatter.Select(cell => cell + offset));
            Dictionary<Vector2Int, CellMatter> before = null;
            var backups = new List<ReplacedBuilding>();
            if (recordUndo != null)
            {
                foreach (var replacement in replacements.OrderByDescending(building => building.Def.IsFoundation))
                    if (BuildingMove.TryCapture(replacement, out var snapshot))
                        backups.Add(new ReplacedBuilding(snapshot));
            }
            if (recordUndo != null && backups.Count == replacements.Count)
                before = movingMatter.Concat(destinationMatter).Distinct()
                    .Where(position => !constructedSource.Contains(position) &&
                        !backups.Any(item => item.Move.OccupiesMatter && item.Move.Cells.Any(cell => Position(cell) == position)))
                    .ToDictionary(position => position,
                        position => CellMatter.Read(Grid.XYToCell(position.x, position.y)));

            var displaced = new Dictionary<Vector2Int, CellMatter>();
            var terrainByPosition = terrain.ToDictionary(entry => entry.Position, entry => entry.Matter);
            var retainedWater = new HashSet<Vector2Int>();
            if (!itemOnly)
            {
                var replacedTiles = new HashSet<Vector2Int>(replacements
                    .Where(building => building.GetComponent<SimCellOccupier>()?.doReplaceElement == true)
                    .SelectMany(building => building.PlacementCells).Select(Position));
                foreach (var destination in destinationMatter.Where(position => !movingMatter.Contains(position)))
                {
                    if (!replacedTiles.Contains(destination))
                    {
                        // Follow the translation backwards to the source cell
                        // vacated by this chain of overlapping cells.
                        var vacated = destination - offset;
                        while (destinationMatter.Contains(vacated))
                            vacated -= offset;
                        var destinationMatterBeforePaste = CellMatter.Read(Grid.XYToCell(destination.x, destination.y));
                        if (destinationMatterBeforePaste.IsLiquid &&
                            terrainByPosition.TryGetValue(destination - offset, out var incoming) && incoming.IsGasOrVacuum)
                        {
                            // Air should not drain a pool when moving furniture into it.
                            retainedWater.Add(destination);
                            displaced.Add(vacated, incoming);
                        }
                        else
                            displaced.Add(vacated, destinationMatterBeforePaste);
                    }
                }
            }

            bool overlaps = cells.Any(cell => cells.Contains(cell + offset));
            if (overlaps)
            {
                foreach (var item in buildings)
                    item.DetachContents();
                CutSources();
            }

            foreach (var replacement in replacements.OrderBy(building => building.Def.IsFoundation))
            {
                foreach (var storage in replacement.GetComponents<Storage>())
                    storage.DropAll();
                var backup = backups.Find(item => ReferenceEquals(item.Move.Source, replacement));
                var refund = replacement.GetComponent<Deconstructable>().ForceDestroyAndGetMaterials();
                if (backup != null && refund != null)
                    backup.Refund.AddRange(refund.Where(item => item != null));
            }

            // Let the game unregister buildings before reusing their layers.
            if (replacements.Count > 0 || (overlaps && buildings.Count > 0))
            {
                yield return null;
                yield return null;
                if (replacements.Any(building => building != null) ||
                    (overlaps && buildings.Any(item => item.Source != null)))
                {
                    foreach (var clone in staged.Concat(restoring))
                        Util.KDestroyGameObject(clone);
                    throw new InvalidOperationException("Building cleanup did not finish.");
                }
            }

            if (!itemOnly)
            {
                foreach (var cell in movingMatter)
                    if (overlaps || !constructedSource.Contains(cell))
                        CellMatter.Vacuum(Grid.XYToCell(cell.x, cell.y));
                foreach (var entry in terrain)
                {
                    var dest = entry.Position + offset;
                    if (!retainedWater.Contains(dest))
                        entry.Matter.Write(Grid.XYToCell(dest.x, dest.y), 1f);
                }
                foreach (var cell in constructedSource)
                {
                    var dest = cell + offset;
                    CellMatter.Vacuum(Grid.XYToCell(dest.x, dest.y));
                }
            }

            for (int index = 0; index < buildings.Count; index++)
                staged[index].SetActive(true);

            for (int index = 0; index < buildings.Count; index++)
            {
                var item = buildings[index];
                item.RestoreSettings(staged[index]);
                item.RestoreContents(staged[index]);
            }

            if (!overlaps)
            {
                CutSources();
                if (buildings.Count > 0)
                {
                    yield return null;
                    yield return null;
                    if (buildings.Any(item => item.Source != null))
                        throw new InvalidOperationException("Source cleanup did not finish.");
                }
                if (!itemOnly)
                    foreach (var cell in constructedSource)
                        CellMatter.Vacuum(Grid.XYToCell(cell.x, cell.y));
            }

            foreach (var entry in displaced)
                entry.Value.Write(Grid.XYToCell(entry.Key.x, entry.Key.y), 1f);

            for (int index = 0; index < buildings.Count; index++)
                buildings[index].RestoreAssignment(staged[index]);
            // Move source debris as existing entities. Destination debris is
            // deliberately excluded from the replacement list and stays put.
            foreach (var pickup in looseItems)
            {
                if (pickup == null || pickup.GetComponent<KPrefabID>().HasTag(GameTags.Stored))
                    continue;
                pickup.transform.position += new Vector3(offset.x, offset.y);
                pickup.UpdateCachedCell(Grid.PosToCell(pickup.transform.position));
            }

            if (undoTerrain != null)
                foreach (var entry in undoTerrain)
                    entry.Value.Write(Grid.XYToCell(entry.Key.x, entry.Key.y), 1f);

            if (undoBuildings != null)
            {
                for (int index = 0; index < undoBuildings.Count; index++)
                {
                    var backup = undoBuildings[index];
                    if (backup.Move.OccupiesMatter)
                        foreach (int cell in backup.Move.Cells)
                            CellMatter.Vacuum(cell);
                    restoring[index].SetActive(true);
                    backup.Restore(restoring[index]);
                }
            }

            if (before != null)
            {
                var reverse = new MoveSelection(new RectInt(origin, Area.size), world, itemOnly)
                {
                    ReverseOffset = -offset,
                    undoTerrain = before,
                    undoBuildings = backups
                };
                reverse.cells.UnionWith(cells.Select(cell => cell + offset));
                reverse.movingMatter.UnionWith(destinationMatter);
                reverse.looseItems.UnionWith(looseItems);
                foreach (var clone in staged)
                    if (BuildingMove.TryCapture(clone.GetComponent<BuildingComplete>(), out var item))
                        reverse.buildings.Add(item);
                if (reverse.buildings.Count == buildings.Count)
                {
                    foreach (var entry in terrain)
                        reverse.terrain.Add(new TerrainMove(entry.Position + offset, entry.Matter));
                    recordUndo(reverse);
                }
            }
            yield return string.Empty;
        }

        private sealed class ReplacedBuilding
        {
            internal readonly BuildingMove Move;
            internal readonly List<GameObject> Refund = new List<GameObject>();
            private readonly GameObject[][] contents;

            internal ReplacedBuilding(BuildingMove move)
            {
                Move = move;
                contents = move.Source.GetComponents<Storage>()
                    .Select(storage => storage.items.Where(item => item != null).ToArray()).ToArray();
            }

            internal bool CanRestore() => Refund.Concat(contents.SelectMany(items => items))
                .All(item => item != null && !item.GetComponent<KPrefabID>().HasTag(GameTags.Stored));

            internal void Restore(GameObject clone)
            {
                foreach (var item in Refund)
                    Util.KDestroyGameObject(item);
                Move.RestoreSettings(clone);
                Move.RestoreAssignment(clone);
                var stores = clone.GetComponents<Storage>();
                for (int index = 0; index < contents.Length; index++)
                    foreach (var item in contents[index])
                        stores[index].Store(item, true, false, false, false);
            }
        }

        private void CutSources()
        {
            for (int index = buildings.Count - 1; index >= 0; index--)
            {
                buildings[index].ReleaseAssignment();
                DeconstructionCost.Cut(buildings[index].Deconstructable);
            }
        }

        internal string DescribeSelection() =>
            buildings.Count + " buildings · " + terrain.Count + " terrain cells\nTesting: no material cost.";

        internal void DrawSource()
        {
            foreach (var cell in cells)
                DesignMode.DrawArea(new RectInt(cell, Vector2Int.one), new Color(0.35f, 0.8f, 1f, 0.7f), 0.15f);
        }

        internal void UpdateGhosts(Vector2Int origin, bool valid)
        {
            var offset = origin - Area.position;
            foreach (var item in buildings)
                item.UpdateGhost(offset, valid);
        }

        internal void ClearGhosts()
        {
            foreach (var item in buildings)
                item.ClearGhost();
        }

        internal void DrawPreview(Vector2Int origin, bool valid)
        {
            var offset = origin - Area.position;
            var color = valid ? new Color(0.44f, 1f, 0.73f, 0.85f) : new Color(1f, 0.35f, 0.29f, 0.85f);
            DesignMode.DrawArea(new RectInt(origin, Area.size), color);
            foreach (var cell in cells)
                DesignMode.DrawArea(new RectInt(cell + offset, Vector2Int.one),
                    new Color(color.r, color.g, color.b, 0.32f), 0.12f);
        }
        private static bool TryCell(Vector2Int position, int world, out int cell)
        {
            cell = -1;
            if (position.x < 0 || position.x >= Grid.WidthInCells || position.y < 0 || position.y >= Grid.HeightInCells)
                return false;
            cell = Grid.XYToCell(position.x, position.y);
            return Grid.IsValidCell(cell) && Grid.WorldIdx[cell] == world && Grid.IsVisible(cell);
        }

        private static IEnumerable<Pickupable> PickupablesAt(int cell)
        {
            if (!Grid.IsValidCell(cell))
                yield break;
            var head = Grid.Objects[cell, (int)ObjectLayer.Pickupables]?.GetComponent<Pickupable>();
            for (var node = head?.objectLayerListItem; node != null; node = node.nextItem)
                if (node.pickupable != null)
                    yield return node.pickupable;
        }

        private static bool IsLiving(Pickupable pickup)
        {
            var prefab = pickup.GetComponent<KPrefabID>();
            return prefab != null && (prefab.HasTag(GameTags.Creature) || prefab.HasTag(GameTags.BaseMinion));
        }

        private static IEnumerable<GameObject> ObjectsAt(int cell)
        {
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
            {
                // Loose floor debris belongs to the floor, not the pasted
                // building layers. It never makes a destination invalid.
                if (layer == (int)ObjectLayer.Pickupables)
                    continue;
                var obj = Grid.Objects[cell, layer];
                if (obj != null && !(obj.TryGetComponent<Pickupable>(out var pickup) && IsLiving(pickup)))
                    yield return obj;
            }
        }

        private readonly struct TerrainMove
        {
            internal readonly Vector2Int Position;
            internal readonly CellMatter Matter;


            internal TerrainMove(Vector2Int position, CellMatter matter)
            {
                Position = position;
                Matter = matter;

            }
        }

        private readonly struct CellMatter
        {
            private readonly SimHashes element;
            private readonly float mass;
            private readonly float temperature;
            private readonly byte disease;
            private readonly int germs;

            private CellMatter(int cell)
            {
                element = Grid.Element[cell].id;
                mass = Grid.Mass[cell];
                temperature = Grid.Temperature[cell];
                disease = Grid.DiseaseIdx[cell];
                germs = Grid.DiseaseCount[cell];
            }

            internal static CellMatter Read(int cell) => new CellMatter(cell);
            internal bool IsSolid => ElementLoader.FindElementByHash(element).IsSolid;
            internal bool IsLiquid => ElementLoader.FindElementByHash(element).IsLiquid;
            internal bool IsGasOrVacuum => ElementLoader.FindElementByHash(element).IsGas || element == SimHashes.Vacuum;

            internal static void Vacuum(int cell)
            {
                SimMessages.ReplaceElement(cell, SimHashes.Vacuum, CellEventLogger.Instance.SandBoxTool,
                    0f, Grid.Temperature[cell], byte.MaxValue, 0, -1);
            }

            internal void Write(int cell, float retained)
            {
                SimMessages.ReplaceElement(cell, element, CellEventLogger.Instance.SandBoxTool,
                    mass * retained, temperature, disease, (int)(germs * retained), -1);
            }
        }
    }
}
