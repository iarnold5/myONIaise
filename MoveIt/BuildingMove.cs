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
        private readonly Vector3 position;
        private readonly Orientation orientation;
        private readonly Tag[] materials;
        private readonly float mass;
        private readonly float temperature;
        private readonly byte disease;
        private readonly int germs;
        private readonly int previousMoves;

        internal BuildingDef Def => source.Def;
        internal Deconstructable Deconstructable { get; }
        internal int[] Cells { get; }
        internal bool IsAvailable => source != null && Deconstructable != null &&
            !Deconstructable.HasBeenDestroyed && !Deconstructable.IsMarkedForDeconstruction();

        private BuildingMove(BuildingComplete source, Deconstructable cut, PrimaryElement element, Tag[] materials)
        {
            this.source = source;
            Deconstructable = cut;
            this.materials = (Tag[])materials.Clone();
            Cells = (int[])source.PlacementCells.Clone();
            position = source.transform.position;
            orientation = source.Orientation;
            mass = element.Mass;
            temperature = element.Temperature;
            disease = element.DiseaseIdx;
            germs = element.DiseaseCount;
            previousMoves = DeconstructionCost.ReadMoveCount(source.GetComponent<KPrefabID>());
        }

        internal static bool TryCapture(BuildingComplete source, out BuildingMove movement)
        {
            movement = null;
            var cut = source.GetComponent<Deconstructable>();
            var element = source.GetComponent<PrimaryElement>();
            if (cut == null || element == null || !(element.Mass > 0f) ||
                !AllowDeconstruction(cut) || cut.HasBeenDestroyed || cut.IsMarkedForDeconstruction())
                return false;

            var tags = ConstructionElements(cut);
            if (tags == null || tags.Length == 0 ||
                DeconstructionCost.ReadMoveCount(source.GetComponent<KPrefabID>()) >= DeconstructionCost.MaxMoves)
                return false;

            movement = new BuildingMove(source, cut, element, tags);
            return true;
        }

        private Vector3 Translated(Vector2Int offset)
            => position + new Vector3(offset.x, offset.y);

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

        internal void Stage(Vector2Int offset, List<GameObject> staged)
        {
            // Set orientation and materials before OnSpawn registers the
            // footprint. BuildingDef.Create activates too early for this.
            var clone = GameUtil.KInstantiate(Def.BuildingComplete, Translated(offset), Def.SceneLayer, null, 0);
            staged.Add(clone);
            clone.name = Def.BuildingComplete.name;
            clone.GetComponent<Rotatable>()?.SetOrientation(orientation);
            var element = clone.GetComponent<PrimaryElement>();
            element.ElementID = source.GetComponent<PrimaryElement>().ElementID;
            element.Mass = mass * MoveSelection.Retained;
            element.Temperature = temperature;
            element.AddDisease(disease, (int)(germs * MoveSelection.Retained), "Move It");
            ConstructionElements(clone.GetComponent<Deconstructable>()) = (Tag[])materials.Clone();
            DeconstructionCost.SetMoveCount(clone.GetComponent<KPrefabID>(), previousMoves + 1);
            clone.SetActive(true);
        }
    }

    internal static class DeconstructionCost
    {
        internal const int MaxMoves = 64;
        private static Deconstructable cutting;
        private static Tag CostTag(int count) => new Tag("MoveIt_MaterialLoss_" + count);

        internal static int ReadMoveCount(KPrefabID prefab)
        {
            for (int count = 1; count <= MaxMoves; count++)
                if (prefab.HasTag(CostTag(count)))
                    return count;
            return 0;
        }

        internal static void SetMoveCount(KPrefabID prefab, int count)
        {
            // A serialized prefab tag survives save/load. ONI calculates
            // normal refunds from the shared recipe, so the per-instance
            // loss must also be applied when a moved building is dismantled.
            prefab.AddTag(CostTag(count), true);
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
                int moves = ReadMoveCount(__instance.GetComponent<KPrefabID>());
                if (moves > 0)
                    src_mass *= Mathf.Pow(MoveSelection.Retained, moves);
            }
        }
    }
}
