using HarmonyLib;
using UnityEngine;

namespace MoveIt
{
    public sealed class Mod : KMod.UserMod2
    {
        public override void OnLoad(Harmony harmony)
        {
            base.OnLoad(harmony);
        }
    }

    // The controller belongs to this colony's Game object. Leaving the colony
    // disposes the temporary selection with it and gives the next save a fresh tool.
    [HarmonyPatch(typeof(Game), "OnSpawn")]
    internal static class AttachController
    {
        private static void Postfix(Game __instance)
        {
            __instance.gameObject.AddComponent<DesignMode>();
        }
    }

    [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.OnKeyDown))]
    internal static class MapInputDown
    {
        private static bool Prefix(KButtonEvent e) => Game.Instance?.GetComponent<DesignMode>()?.HandleMapInput(e, true) != true;
    }

    [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.OnKeyUp))]
    internal static class MapInputUp
    {
        private static bool Prefix(KButtonEvent e) => Game.Instance?.GetComponent<DesignMode>()?.HandleMapInput(e, false) != true;
    }
}

namespace MoveIt
{
    public sealed class MoveInterfaceTool : InterfaceTool
    {
        internal const string ToolName = nameof(MoveInterfaceTool);

        protected override void OnActivateTool()
        {
            base.OnActivateTool();
            Game.Instance?.GetComponent<DesignMode>()?.Begin();
        }

        protected override void OnDeactivateTool(InterfaceTool newTool)
        {
            Game.Instance?.GetComponent<DesignMode>()?.ToolClosed();
            base.OnDeactivateTool(newTool);
        }
    }

    [HarmonyPatch(typeof(PlayerController), "OnPrefabInit")]
    internal static class RegisterMoveTool
    {
        private static void Postfix(PlayerController __instance, ref InterfaceTool[] ___tools)
        {
            var tool = new GameObject(MoveInterfaceTool.ToolName);
            tool.SetActive(false);
            tool.transform.SetParent(__instance.transform, false);
            var component = tool.AddComponent<MoveInterfaceTool>();
            tool.SetActive(true);
            tool.SetActive(false);
            System.Array.Resize(ref ___tools, ___tools.Length + 1);
            ___tools[___tools.Length - 1] = component;
        }
    }

    [HarmonyPatch(typeof(ToolMenu), "CreateBasicTools")]
    internal static class RegisterMoveButton
    {
        private static void Postfix(System.Collections.Generic.List<ToolMenu.ToolCollection> ___basicTools)
        {
            var icon = MoveHud.GetIcon();
            Assets.Sprites[(HashedString)icon.name] = icon;
            ___basicTools.Add(ToolMenu.CreateToolCollection("Move It", icon.name, Action.NumActions,
                MoveInterfaceTool.ToolName, "Move buildings and terrain", false));
        }
    }

    [HarmonyPatch(typeof(ToolMenu), "InstantiateCollectionsUI")]
    internal static class MoveButtonRow
    {
        private static void Postfix(System.Collections.Generic.IList<ToolMenu.ToolCollection> __0,
            GameObject ___smallToolTopRow)
        {
            foreach (var collection in __0)
            {
                if (collection.tools.Count != 1 || collection.tools[0].toolName != MoveInterfaceTool.ToolName)
                    continue;
                var toggle = collection.toggle.transform;
                var row = toggle.parent;
                for (int index = 0; index < row.parent.childCount; index++)
                {
                    var sibling = row.parent.GetChild(index);
                    if (!sibling.name.StartsWith(___smallToolTopRow.name, System.StringComparison.Ordinal))
                        continue;
                    if (row != sibling)
                        toggle.SetParent(sibling, false);
                    toggle.SetAsLastSibling();
                    break;
                }
                break;
            }
        }
    }
}
