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
        private static bool Prefix(KButtonEvent e) => DesignMode.Active?.HandleMapInput(e, true) != true;
    }

    [HarmonyPatch(typeof(PlayerController), nameof(PlayerController.OnKeyUp))]
    internal static class MapInputUp
    {
        private static bool Prefix(KButtonEvent e) => DesignMode.Active?.HandleMapInput(e, false) != true;
    }
}
