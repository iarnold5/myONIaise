using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MoveIt
{
    internal sealed class BuildingMove
    {
        private static readonly AccessTools.FieldRef<Deconstructable, Tag[]> ConstructionElements =
            AccessTools.FieldRefAccess<Deconstructable, Tag[]>("constructionElements");
        private static readonly AccessTools.FieldRef<Deconstructable, bool> AllowDeconstruction =
            AccessTools.FieldRefAccess<Deconstructable, bool>("allowDeconstruction");

        private readonly BuildingComplete source;
        private readonly Vector2Int anchor;
        private readonly IAssignableIdentity assignee;
        private readonly Orientation orientation;
        private readonly Tag[] materials;
        private readonly float mass;
        private readonly SimHashes elementId;
        private readonly float temperature;
        private readonly byte disease;
        private readonly int germs;
        private readonly float previousRetention;
        private readonly UtilityConnections[] utilityConnections;
        private GameObject ghost;
        private readonly float? batteryCharge;

        internal BuildingDef Def { get; }
        internal bool OccupiesMatter { get; }
        private static readonly AccessTools.FieldRef<ComplexFabricator, Dictionary<string, int>> RecipeOrders =
            AccessTools.FieldRefAccess<ComplexFabricator, Dictionary<string, int>>("recipeQueueCounts");
        private static readonly AccessTools.FieldRef<ComplexFabricator, Dictionary<string, string>> RecentRecipes =
            AccessTools.FieldRefAccess<ComplexFabricator, Dictionary<string, string>>("mostRecentRecipeSelectionByCategory");

        private readonly int? hitPoints;
        private readonly PrioritySetting? priority;
        private readonly HashSet<Tag> storageFilter;
        private readonly Dictionary<string, int> recipeOrders;
        private readonly Dictionary<string, string> recentRecipes;
        private Action<GameObject> restoreContents;
        internal bool HasBuildingGhost => Def.BuildingPreview != null &&
            Def.BuildingPreview.GetComponent<KBatchedAnimController>() != null;
        internal BuildingComplete Source => source;

        internal Deconstructable Deconstructable { get; }
        internal int[] Cells { get; }
        internal bool IsAvailable => source != null && Deconstructable != null &&
            !Deconstructable.HasBeenDestroyed && !Deconstructable.IsMarkedForDeconstruction();

        private BuildingMove(BuildingComplete source, Deconstructable cut, PrimaryElement element, Tag[] materials)
        {
            this.source = source;
            Def = source.Def;
            OccupiesMatter = source.GetComponent<SimCellOccupier>()?.doReplaceElement == true;
            hitPoints = source.GetComponent<BuildingHP>()?.HitPoints;
            priority = source.GetComponent<Prioritizable>()?.GetMasterPriority();
            var filter = source.GetComponent<TreeFilterable>()?.GetTags();
            if (filter != null)
                storageFilter = new HashSet<Tag>(filter);
            var fabricator = source.GetComponent<ComplexFabricator>();
            if (fabricator != null)
            {
                if (RecipeOrders(fabricator) is Dictionary<string, int> orders)
                    recipeOrders = new Dictionary<string, int>(orders);
                if (RecentRecipes(fabricator) is Dictionary<string, string> recent)
                    recentRecipes = new Dictionary<string, string>(recent);
            }
            Deconstructable = cut;
            this.materials = (Tag[])materials.Clone();
            Cells = (int[])source.PlacementCells.Clone();
            anchor = MoveSelection.Position(Grid.PosToCell(source));
            assignee = source.GetComponent<Assignable>()?.assignee;
            orientation = source.Orientation;
            mass = element.Mass;
            elementId = element.ElementID;
            batteryCharge = source.GetComponent<Battery>()?.JoulesAvailable;
            temperature = element.Temperature;
            disease = element.DiseaseIdx;
            germs = element.DiseaseCount;
            previousRetention = DeconstructionCost.ReadRetention(source.GetComponent<KPrefabID>());

            // Mayall's Blueprints informed the handling of conduit and wire masks.
            // The network manager owns the live connection mask. Capture it
            // while the source is intact, including deliberately missing edges.
            int networkCell = Grid.PosToCell(source);
            utilityConnections = source.GetComponents<KAnimGraphTileVisualizer>()
                .Select(visualizer => visualizer.connectionManager?.GetConnections(networkCell,
                    visualizer.isPhysicalBuilding) ?? visualizer.Connections)
                .ToArray();
        }

        internal static bool CanCapture(BuildingComplete source)
        {
            var cut = source.GetComponent<Deconstructable>();
            var element = source.GetComponent<PrimaryElement>();
            return cut != null && element != null && element.Mass > 0f &&
                AllowDeconstruction(cut) && !cut.HasBeenDestroyed && !cut.IsMarkedForDeconstruction() &&
                GetMaterials(source, cut, element).Length > 0;
        }

        private static Tag[] GetMaterials(BuildingComplete source, Deconstructable cut, PrimaryElement element)
        {

            // World-generated or sandbox-built single-material structures may
            // lack a deconstruction record. Their primary element is the material.
            if (source.Def.Mass?.Length == 1)
            {
                var material = ElementLoader.FindElementByHash(element.ElementID);
                if (material != null)
                    return new[] { material.tag };
            }
            return ConstructionElements(cut) ?? Array.Empty<Tag>();
        }

        internal static bool TryCapture(BuildingComplete source, out BuildingMove movement)
        {
            movement = null;
            if (!CanCapture(source))
                return false;
            var cut = source.GetComponent<Deconstructable>();
            var element = source.GetComponent<PrimaryElement>();
            movement = new BuildingMove(source, cut, element, GetMaterials(source, cut, element));
            return true;
        }

        private Vector3 Translated(Vector2Int offset)
        {
            var target = anchor + offset;
            return Grid.CellToPosCBC(Grid.XYToCell(target.x, target.y), Def.SceneLayer);
        }

        internal void ReleaseAssignment()
        {
            if (assignee != null)
                source.GetComponent<Assignable>()?.Unassign();
        }

        internal void RestoreAssignment(GameObject clone)
        {
            var destination = clone.GetComponent<Assignable>();
            if (assignee != null && destination != null && destination.CanAssignTo(assignee))
                destination.Assign(assignee);
        }

        internal bool CanPlace(Vector2Int offset, out string reason)
        {
            bool valid = Def.IsValidBuildLocation(Def.BuildingComplete, Translated(offset), orientation,
                out reason, false);
            if (!valid && string.IsNullOrWhiteSpace(reason))
                reason = "A building cannot be placed at this destination.";
            return valid;
        }

        internal bool HasTranslatedFloor(List<BuildingMove> selection, Vector2Int offset)
        {
            if (Def.BuildLocationRule != BuildLocationRule.OnFloor)
                return false;

            // This fallback is confined to floor furniture. ONI updates the
            // simulation's solid cells asynchronously when staged tiles spawn.
            foreach (int cell in Cells)
            {
                int below = Grid.CellBelow(cell);
                if (Cells.Contains(below))
                    continue;

                if (!Grid.IsValidCell(below))
                    return false;
                Grid.CellToXY(below, out int x, out int y);
                if (y + offset.y < 0)
                    return false;
                int destination = Grid.XYToCell(x + offset.x, y + offset.y);
                if (!Grid.Solid[destination] &&
                    !selection.Any(item => item.Def.IsFoundation && item.Cells.Contains(below)))
                    return false;
            }
            return true;
        }

        internal void UpdateGhost(Vector2Int offset, bool valid)
        {
            // The game's dedicated preview prefab carries animation and
            // orientation without spawning a complete building or registering its systems.
            var cell = anchor + offset;
            if (!HasBuildingGhost || cell.x < 0 || cell.y < 0 ||
                cell.x >= Grid.WidthInCells || cell.y >= Grid.HeightInCells)
            {
                ClearGhost();
                return;
            }

            var target = Translated(offset);
            if (ghost == null)
            {
                ghost = GameUtil.KInstantiate(Def.BuildingPreview, target, Grid.SceneLayer.BuildingFront, null, 0);
                ghost.GetComponent<Rotatable>()?.SetOrientation(orientation);
                var preview = ghost.GetComponent<KBatchedAnimController>();
                preview.isMovable = true;
                preview.Offset = Def.GetVisualizerOffset();
                ghost.SetActive(true);
            }

            target.z = ghost.transform.position.z;
            var animation = ghost.GetComponent<KBatchedAnimController>();
            if (ghost.transform.position != target)
            {
                ghost.transform.position = target;
                animation.SetDirty();
            }
            animation.TintColour = valid
                ? new Color32(255, 255, 255, 255) : new Color32(255, 95, 82, 190);
        }

        internal void ClearGhost()
        {
            if (ghost != null)
                Util.KDestroyGameObject(ghost);
            ghost = null;
        }

        internal GameObject Prepare(Vector2Int offset, List<GameObject> staged, float retained)
        {
            // Set orientation and materials before OnSpawn registers the
            // footprint. BuildingDef.Create activates too early for this.
            var clone = GameUtil.KInstantiate(Def.BuildingComplete, Translated(offset), Def.SceneLayer, null, 0);
            staged.Add(clone);
            clone.name = Def.BuildingComplete.name;
            clone.GetComponent<Rotatable>()?.SetOrientation(orientation);
            var visualizers = clone.GetComponents<KAnimGraphTileVisualizer>();
            if (visualizers.Length != utilityConnections.Length)
                throw new InvalidOperationException("The destination prefab has different utility components.");

            // ONI's visualizer registers this mask with the network manager
            // on spawn. The move only writes its own segments; existing
            // neighboring segments keep their independently configured edges.
            for (int index = 0; index < visualizers.Length; index++)
                visualizers[index].Connections = utilityConnections[index];

            var element = clone.GetComponent<PrimaryElement>();
            element.ElementID = elementId;
            element.Mass = mass * retained;
            element.Temperature = temperature;
            element.AddDisease(disease, (int)(germs * retained), "Move It");
            ConstructionElements(clone.GetComponent<Deconstructable>()) = (Tag[])materials.Clone();
            DeconstructionCost.SetRetention(clone.GetComponent<KPrefabID>(), previousRetention * retained);
            // Seed the same serialized fields ONI reads when a saved fabricator
            // spawns, before its runtime recipe and order lists are initialized.
            var fabricator = clone.GetComponent<ComplexFabricator>();
            if (fabricator != null)
            {
                if (recipeOrders != null)
                    RecipeOrders(fabricator) = new Dictionary<string, int>(recipeOrders);
                if (recentRecipes != null)
                    RecentRecipes(fabricator) = new Dictionary<string, string>(recentRecipes);
            }
            return clone;
        }

        internal void RestoreSettings(GameObject clone)
        {
            var building = clone.GetComponent<BuildingComplete>();
            // Native fabrication settings can refresh the queue before its
            // parallel order lists are initialized (including on paused moves).
            if (source != null && clone.GetComponent<ComplexFabricator>() == null)
                building.Trigger((int)GameHashes.CopySettings, source.gameObject);
            if (priority.HasValue)
                clone.GetComponent<Prioritizable>()?.SetMasterPriority(priority.Value);
            if (storageFilter != null)
                clone.GetComponent<TreeFilterable>()?.UpdateFilters(storageFilter);
            if (hitPoints.HasValue)
                clone.GetComponent<BuildingHP>()?.SetHitPoints(hitPoints.Value);
            var battery = clone.GetComponent<Battery>();
            if (battery != null && batteryCharge.HasValue)
            {
                float difference = batteryCharge.Value - battery.JoulesAvailable;
                if (difference > 0f)
                    battery.AddEnergy(difference);
                else if (difference < 0f)
                    battery.ConsumeEnergy(-difference);
            }
        }

        internal void DetachContents()
        {
            var stores = source.GetComponents<Storage>();
            var items = stores.Select(storage => storage.items.Where(item => item != null).ToArray()).ToArray();
            for (int index = 0; index < stores.Length; index++)
                foreach (var item in items[index])
                    stores[index].Remove(item, false);

            var oldWire = source.GetComponent<Wire>();
            bool wireDisconnected = oldWire != null && oldWire.IsDisconnected();
            var oldPipe = source.GetComponent<Conduit>();
            bool pipeDisconnected = oldPipe != null && oldPipe.IsDisconnected();
            var pipeFlow = oldPipe != null ? oldPipe.GetFlowManager() : null;
            int from = oldPipe != null ? oldPipe.GetNetworkCell() : Grid.PosToCell(source);
            var contents = pipeFlow != null && pipeFlow.HasConduit(from) ? pipeFlow.GetContents(from) : default;
            if (contents.mass > 0f)
                pipeFlow.SetContents(from, default);

            var railFlow = source.GetComponent<SolidConduit>() != null ? SolidConduit.GetFlowManager() : null;
            var cargo = railFlow != null && railFlow.HasConduit(from) ? railFlow.RemovePickupable(from) : null;

            restoreContents = clone =>
            {
                var destinationStores = clone.GetComponents<Storage>();
                for (int index = 0; index < items.Length; index++)
                    foreach (var item in items[index])
                        destinationStores[index].Store(item, true, false, false, false);

                if (wireDisconnected)
                    clone.GetComponent<Wire>().Disconnect();
                var pipe = clone.GetComponent<Conduit>();
                if (pipe != null)
                {
                    int to = pipe.GetNetworkCell();
                    if (contents.mass > 0f && pipeFlow.HasConduit(to))
                        pipeFlow.SetContents(to, contents);
                    if (pipeDisconnected)
                        pipe.Disconnect();
                }

                int destination = Grid.PosToCell(clone);
                if (cargo != null && railFlow.HasConduit(destination))
                    railFlow.SetContents(destination, cargo);
            };
        }

        internal void RestoreContents(GameObject clone)
        {
            if (restoreContents == null)
                DetachContents();
            restoreContents(clone);
            restoreContents = null;
        }
    }

    internal static class DeconstructionCost
    {
        private const int RetentionScale = 1_000_000;
        private static readonly Tag RetentionMarker = new Tag("MoveIt_Retention");
        private static Deconstructable cutting;

        private static Tag RetentionBit(int bit) => new Tag("MoveIt_RetentionBit_" + bit);

        internal static float ReadRetention(KPrefabID prefab)
        {
            if (prefab.HasTag(RetentionMarker))
            {
                int value = 0;
                for (int bit = 0; bit < 20; bit++)
                    if (prefab.HasTag(RetentionBit(bit)))
                        value |= 1 << bit;
                return value / (float)RetentionScale;
            }

            // Version 0.2 stored the number of moves at the former fixed 20% rate.
            for (int count = 1; count <= 64; count++)
                if (prefab.HasTag(new Tag("MoveIt_MaterialLoss_" + count)))
                    return Mathf.Pow(0.8f, count);
            return 1f;
        }

        internal static void SetRetention(KPrefabID prefab, float retained)
        {
            // Serialize the cumulative refund multiplier without altering the
            // shared recipe or depending on today's configured loss setting.
            if (retained >= 1f)
                return;
            prefab.AddTag(RetentionMarker, true);
            int value = Mathf.RoundToInt(retained * RetentionScale);
            for (int bit = 0; bit < 20; bit++)
                if ((value & (1 << bit)) != 0)
                    prefab.AddTag(RetentionBit(bit), true);
        }

        internal static void Cut(Deconstructable source)
        {
            cutting = source;
            try
            {
                source.ForceDestroyAndGetMaterials();
            }
            finally
            {
                cutting = null;
            }
        }

        [HarmonyPatch(typeof(Deconstructable), "SpawnItemsFromConstruction",
            typeof(float), typeof(byte), typeof(int), typeof(WorkerBase))]
        private static class SuppressCutRefund
        {
            private static bool Prefix(Deconstructable __instance, ref List<GameObject> __result)
            {
                if (!ReferenceEquals(cutting, __instance))
                    return true;
                __result = new List<GameObject>();
                return false;
            }
        }

        [HarmonyPatch(typeof(Deconstructable), nameof(Deconstructable.SpawnItem))]
        private static class ScaleNormalRefund
        {
            private static void Prefix(Deconstructable __instance, ref float src_mass)
            {
                src_mass *= ReadRetention(__instance.GetComponent<KPrefabID>());
            }
        }
    }
}
