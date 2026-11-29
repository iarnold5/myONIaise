using HarmonyLib;

namespace MoveIt
{
    [HarmonyPatch(typeof(BuildingComplete), "OnSpawn")]
    internal static class MoveItemCard
    {
        private static void Postfix(BuildingComplete __instance)
        {
            if (!MoveSelection.Supports(__instance))
                return;

            // ONI rebuilds the selected object's action card on demand.
            // Register against the building so the subscription follows its lifetime.
            __instance.Subscribe((int)GameHashes.RefreshUserMenu, _ =>
            {
                var game = Game.Instance;
                if (game == null || game.userMenu == null)
                    return;
                game.userMenu.AddButton(__instance.gameObject,
                    new KIconButtonMenu.ButtonInfo("action_copy_settings", "Move It",
                        () => game.GetComponent<DesignMode>()?.BeginItem(__instance),
                        Action.NumActions, tooltipText: "Preview a new location for this building."));
            });
        }
    }
}
