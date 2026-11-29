using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MoveIt
{
    internal sealed class MoveSelection
    {
        internal const float Retained = 0.8f;
        private const int MaxCells = 1024;

        // Re-instantiating arbitrary prefabs can lose hidden state or leave
        // stale network registrations. Start with known structural/furniture
        // prefabs and reject the entire drag if it contains another object.
        private static readonly HashSet<string> Supported = new HashSet<string>
        {
            "Tile", "GasPermeableMembrane", "MeshTile", "InsulationTile", "MetalTile",
            "PlasticTile", "BunkerTile", "CarpetTile", "Ladder", "PlasticLadder",
            "FirePole", "ExteriorWall", "Bed", "MessTable", "DiningTable"
        };

        internal RectInt Area { get; }
        private readonly int world;
        private readonly List<BuildingMove> buildings = new List<BuildingMove>();
        private readonly List<TerrainMove> terrain = new List<TerrainMove>();

        private MoveSelection(RectInt area, int world)
        {
            Area = area;
            this.world = world;
        }

        internal static bool TryCapture(RectInt area, int world, out MoveSelection selection, out string reason)
        {
            selection = null;
            if ((long)area.width * area.height > MaxCells)
            {
                reason = "Select at most 1,024 cells.";
                return false;
            }

            var candidate = new MoveSelection(area, world);
            var seen = new HashSet<BuildingComplete>();
            foreach (var position in area.allPositionsWithin)
            {
                if (!TryCell(position, world, out int cell))
                {
                    reason = "Select revealed cells on the active asteroid.";
                    return false;
                }

                bool buildingTile = false;
                foreach (var obj in ObjectsAt(cell))
                {
                    var building = obj.GetComponent<BuildingComplete>();
                    if (building == null || !Supported.Contains(building.Def.PrefabID))
                    {
                        reason = "Selection contains an object this version cannot relocate.";
                        return false;
                    }

                    buildingTile |= building.Def.IsFoundation;
                    if (!seen.Add(building))
                        continue;

                    if (building.PlacementCells == null || building.PlacementCells.Length == 0 ||
                        building.PlacementCells.Any(occupied => !AreaContains(area, occupied)))
                    {
                        reason = "Include the full footprint of each building.";
                        return false;
                    }

                    if (!BuildingMove.TryCapture(building, out var movement))
                    {
                        reason = "A building has unavailable materials or is marked for deconstruction.";
                        return false;
                    }

                    candidate.buildings.Add(movement);
                }

                // Solid constructed tiles are represented both by a building and
                // by the sim. Let SimCellOccupier move that representation via
                // normal spawn/cleanup, otherwise we would count mass twice.
                var element = Grid.Element[cell];
                if (!buildingTile && element.id == SimHashes.Unobtanium)
                {
                    reason = "Neutronium cannot be moved.";
                    return false;
                }
                if (!buildingTile && (element.IsSolid || element.IsLiquid) && Grid.Mass[cell] > 0f)
                    candidate.terrain.Add(new TerrainMove(position, CellMatter.Read(cell)));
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

        internal bool ValidateDestination(Vector2Int origin, out string reason)
        {
            var target = new RectInt(origin, Area.size);
            if (Area.Overlaps(target))
            {
                reason = "Choose a destination outside the source area.";
                return false;
            }

            foreach (var position in target.allPositionsWithin)
            {
                if (!TryCell(position, world, out var cell))
                {
                    reason = "The destination must be revealed and on this asteroid.";
                    return false;
                }

                var element = Grid.Element[cell];
                if (Grid.Solid[cell] || element.IsLiquid || ObjectsAt(cell).Any())
                {
                    reason = "The destination rectangle must be clear.";
                    return false;
                }
            }

            var offset = origin - Area.position;
            foreach (var item in buildings)
            {
                if (!item.IsAvailable)
                {
                    reason = "A source building changed. Cancel and reselect.";
                    return false;
                }

                // Allow floor furniture supported by a selected foundation to
                // reach the staging pass, where ONI checks it again after tiles
                // are present. Reject any other invalid placement immediately.
                if (!item.CanPlace(offset, out reason) &&
                    !item.HasTranslatedFloor(buildings, offset))
                    return false;
            }

            reason = null;
            return true;
        }

        internal bool TryPaste(Vector2Int origin, out string reason)
        {
            if (!ValidateDestination(origin, out reason))
                return false;

            var offset = origin - Area.position;
            var staged = new List<GameObject>();
            try
            {
                // Stage all buildings before cutting the source. If a footprint
                // fails native validation, remove staged objects without loot.
                foreach (var item in buildings)
                {
                    if (!item.CanPlace(offset, out reason) && !item.HasTranslatedFloor(buildings, offset))
                    {
                        RemoveStaged(staged);
                        return false;
                    }
                    item.Stage(offset, staged);
                }
            }
            catch
            {
                RemoveStaged(staged);
                throw;
            }

            // Capture the displaced atmosphere before submitting any sim jobs.
            // Put it back at the source so moving terrain does not erase or
            // duplicate the destination's gas. Its mass is not subject to loss.
            foreach (var entry in terrain)
            {
                int source = Grid.XYToCell(entry.Position.x, entry.Position.y);
                var dest = entry.Position + offset;
                int destination = Grid.XYToCell(dest.x, dest.y);
                var displaced = CellMatter.Read(destination);
                displaced.Write(source, 1f);
                entry.Matter.Write(destination, Retained);
            }

            // Use native deconstruction/cleanup so layer lists, occupiers and
            // tile renderers are released. The destination already represents
            // the remaining material, so the original yields no debris.
            for (int index = buildings.Count - 1; index >= 0; index--)
                DeconstructionCost.Cut(buildings[index].Deconstructable);

            reason = null;
            return true;
        }

        private static void RemoveStaged(List<GameObject> staged)
        {
            for (int index = staged.Count - 1; index >= 0; index--)
                Util.KDestroyGameObject(staged[index]);
        }

        internal void DrawPreview(Vector2Int origin, bool valid)
        {
            var offset = origin - Area.position;
            var border = valid ? new Color(0.25f, 0.9f, 1f, 0.22f) : new Color(1f, 0.28f, 0.25f, 0.27f);
            var fill = border;
            fill.a = 0.48f;
            DesignMode.DrawArea(new RectInt(origin, Area.size), border);
            foreach (var entry in terrain)
                DesignMode.DrawArea(new RectInt(entry.Position + offset, Vector2Int.one), fill);
            foreach (var item in buildings)
                foreach (int cell in item.Cells)
                {
                    Grid.CellToXY(cell, out int x, out int y);
                    DesignMode.DrawArea(new RectInt(new Vector2Int(x, y) + offset, Vector2Int.one), fill);
                }
        }

        private static bool TryCell(Vector2Int position, int world, out int cell)
        {
            cell = -1;
            if (position.x < 0 || position.x >= Grid.WidthInCells || position.y < 0 || position.y >= Grid.HeightInCells)
                return false;
            cell = Grid.XYToCell(position.x, position.y);
            return Grid.IsValidCell(cell) && Grid.WorldIdx[cell] == world && Grid.IsVisible(cell);
        }

        private static bool AreaContains(RectInt area, int cell)
        {
            if (!Grid.IsValidCell(cell))
                return false;
            Grid.CellToXY(cell, out int x, out int y);
            return area.Contains(new Vector2Int(x, y));
        }

        private static IEnumerable<GameObject> ObjectsAt(int cell)
        {
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
            {
                var obj = Grid.Objects[cell, layer];
                if (obj != null)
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

            internal void Write(int cell, float retained)
            {
                SimMessages.ReplaceElement(cell, element, CellEventLogger.Instance.SandBoxTool,
                    mass * retained, temperature, disease, (int)(germs * retained), -1);
            }
        }
    }
}
