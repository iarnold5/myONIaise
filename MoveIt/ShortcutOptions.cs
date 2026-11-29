using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace MoveIt
{
    // The row index is the index in the mod manager, even when the Mods
    // screen is filtered. Match our static ID before touching any row.
    [HarmonyPatch(typeof(ModsScreen), "BuildDisplay")]
    internal static class AddModOptions
    {
        private const string StaticId = "MoveIt.InteriorDesignSimplified";
        private const string ButtonName = "MoveItOptionsButton";
        private static readonly System.Type RowType = AccessTools.Inner(typeof(ModsScreen), "DisplayedMod");
        private static readonly FieldInfo IndexField = AccessTools.Field(RowType, "mod_index");
        private static readonly FieldInfo TransformField = AccessTools.Field(RowType, "rect_transform");

        private static void Postfix(ModsScreen __instance, IEnumerable ___displayedMods)
        {
            var mods = Global.Instance?.modManager?.mods;
            if (mods == null || ___displayedMods == null || IndexField == null || TransformField == null)
                return;

            foreach (var row in ___displayedMods)
            {
                int index = (int)IndexField.GetValue(row);
                if (index < 0 || index >= mods.Count || mods[index].staticID != StaticId)
                    continue;

                var root = (RectTransform)TransformField.GetValue(row);
                if (root == null || root.Find(ButtonName) != null)
                    return;

                AddMetadata(root);

                // Reuse a visible text button's visual style. Its actions
                // belong to the original row and must be cleared on the clone.
                foreach (var template in root.GetComponentsInChildren<KButton>())
                {
                    if (template.GetComponentInChildren<LocText>() == null)
                        continue;

                    var button = Object.Instantiate(template, root);
                    button.name = ButtonName;
                    button.transform.SetSiblingIndex(Mathf.Min(4, root.childCount - 1));
                    button.ClearOnClick();
                    button.ClearOnPointerEvents();
                    var text = button.GetComponentInChildren<LocText>();
                    text.SetText("Options");
                    var layout = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
                    layout.minWidth = 64;
                    layout.preferredWidth = 72;
                    layout.flexibleWidth = 0;
                    var owner = __instance.gameObject;
                    button.onClick += () =>
                    {
                        var options = owner.GetComponent<ShortcutOptions>() ?? owner.AddComponent<ShortcutOptions>();
                        options.Open(button);
                    };
                    return;
                }
            }
        }
        private static void AddMetadata(RectTransform row)
        {
            foreach (var title in row.GetComponentsInChildren<LocText>())
            {
                if (!title.text.StartsWith("Move It - Interior Design Simplified", System.StringComparison.Ordinal) ||
                    title.transform.Find("Move It metadata") != null)
                    continue;

                var assembly = typeof(AddModOptions).Assembly;
                var updated = System.IO.File.GetLastWriteTime(assembly.Location);
                var container = MoveHud.Rect(title.transform, "Move It metadata");
                container.anchorMin = new Vector2(0f, 0.5f);
                container.anchorMax = new Vector2(1f, 0.5f);
                container.offsetMin = new Vector2(0f, -24f);
                container.offsetMax = new Vector2(0f, -3f);

                title.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
                var margin = title.margin;
                margin.w += title.fontSize;
                title.margin = margin;

                AddMetadataLabel(container, title, "Author: Arnold", 0f, 0.36f);
                AddMetadataLabel(container, title, $"Last Updated: {updated:dd.MM.yyyy HH:mm}", 0.36f, 1f);
                return;
            }
        }
        private static void AddMetadataLabel(RectTransform row, LocText title, string text, float left, float right)
        {
            var label = MoveHud.Label(row, title, text, Mathf.RoundToInt(title.fontSize * 0.72f));
            label.color = new Color(title.color.r, title.color.g, title.color.b, 0.72f);
            label.alignment = TMPro.TextAlignmentOptions.TopLeft;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            var rect = (RectTransform)label.transform;
            rect.anchorMin = new Vector2(left, 0f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }

    public sealed class ShortcutOptions : MonoBehaviour
    {
        private const string Prefix = "MoveIt.InteriorDesignSimplified.";
        private const string KeyPref = Prefix + "Key";
        private const string ModPref = Prefix + "Modifiers";
        private const string PlaceKeyPref = Prefix + "PlaceKey";
        private const string PlaceModPref = Prefix + "PlaceModifiers";
        private const string AddPref = KeyPref + ".AddModifier";
        private const string MaxCellsPref = Prefix + "MaxSelectionCells";
        private const string RemovePref = KeyPref + ".RemoveModifier";
        private const EventModifiers ChordMask = EventModifiers.Control | EventModifiers.Shift | EventModifiers.Alt;
        private const EventModifiers DefaultToggleMods = EventModifiers.Control | EventModifiers.Shift;
        private static readonly string[] ModifierNames = { "Shift", "Alt", "Ctrl" };

        private RectTransform backdrop;
        private LocText toggleText, placeText, addText, removeText;
        private int capture;
        private KeyCode toggleKey, placeKey;
        private EventModifiers toggleMods, placeMods;
        private int add, remove, maxCells;
        private TMPro.TMP_Text maxTilesLabel;
        internal static int MaxCells => Mathf.Clamp(PlayerPrefs.GetInt(MaxCellsPref, 256), 64, 1024);

        private static KeyCode ToggleKey => (KeyCode)PlayerPrefs.GetInt(KeyPref, (int)KeyCode.M);
        private static KeyCode PlaceKey => (KeyCode)PlayerPrefs.GetInt(PlaceKeyPref, (int)KeyCode.CapsLock);
        private static EventModifiers ToggleMods => (EventModifiers)PlayerPrefs.GetInt(ModPref, (int)DefaultToggleMods);
        private static EventModifiers PlaceMods => (EventModifiers)PlayerPrefs.GetInt(PlaceModPref, 0);
        private static int AddModifier => Mathf.Clamp(PlayerPrefs.GetInt(AddPref, 0), 0, 2);
        private static int RemoveModifier => Mathf.Clamp(PlayerPrefs.GetInt(RemovePref, 1), 0, 2);
        internal static string AddLabel => ModifierNames[AddModifier];
        internal static string RemoveLabel => ModifierNames[RemoveModifier];
        internal static string PlaceLabel => ChordLabel(PlaceKey, PlaceMods);
        internal static bool AddHeld => Held(AddModifier);
        internal static bool RemoveHeld => Held(RemoveModifier);
        internal static bool Pressed() => Pressed(ToggleKey, ToggleMods);
        private static bool capsWasHeld;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        internal static bool PlacementPressed()
        {
            // Windows can report Caps Lock as a toggle instead of supplying
            // Unity's normal key-down event. Read the physical press edge.
            if (PlaceKey != KeyCode.CapsLock || Application.platform != RuntimePlatform.WindowsPlayer)
                return Pressed(PlaceKey, PlaceMods);

            bool held = Application.isFocused && (GetAsyncKeyState(0x14) & 0x8000) != 0;
            bool pressed = held && !capsWasHeld;
            capsWasHeld = held;
            return Application.isFocused && HeldModifiers() == PlaceMods &&
                (pressed || Input.GetKeyDown(KeyCode.CapsLock));
        }

        private static bool Held(int modifier) => modifier switch
        {
            0 => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
            1 => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt),
            _ => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
        };

        private static EventModifiers HeldModifiers() =>
            (Held(0) ? EventModifiers.Shift : EventModifiers.None) |
            (Held(1) ? EventModifiers.Alt : EventModifiers.None) |
            (Held(2) ? EventModifiers.Control : EventModifiers.None);

        private static bool Pressed(KeyCode key, EventModifiers modifiers) =>
            key != KeyCode.None && Input.GetKeyDown(key) && HeldModifiers() == modifiers;

        private static string ChordLabel(KeyCode key, EventModifiers modifiers) =>
            ((modifiers & EventModifiers.Control) != 0 ? "Ctrl+" : "") +
            ((modifiers & EventModifiers.Shift) != 0 ? "Shift+" : "") +
            ((modifiers & EventModifiers.Alt) != 0 ? "Alt+" : "") +
            (key == KeyCode.CapsLock ? "Caps Lock" : key.ToString());

        internal void Open(KButton template)
        {
            if (backdrop != null)
                return;

            toggleKey = ToggleKey;
            toggleMods = ToggleMods;
            placeKey = PlaceKey;
            placeMods = PlaceMods;
            maxCells = MaxCells;
            add = AddModifier;
            remove = RemoveModifier;
            var labelTemplate = template.GetComponentInChildren<LocText>();

            backdrop = MoveHud.Panel(transform, "Move It Options backdrop", new Color(0, 0, 0, 0.55f));
            backdrop.anchorMin = Vector2.zero;
            backdrop.anchorMax = Vector2.one;
            backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;
            backdrop.SetAsLastSibling();

            var window = MoveHud.Panel(backdrop, "Move It Options", new Color32(31, 34, 44, 255));
            MoveHud.Dock(window, new Vector2(.5f, .5f), Vector2.zero, new Vector2(465, 291));
            var header = MoveHud.Panel(window, "Title bar", new Color32(123, 61, 91, 255));
            MoveHud.Dock(header, Vector2.up, Vector2.zero, new Vector2(465, 36));
            AddLabelAt(header, labelTemplate, "Move It Options", 14, 7, 400);

            AddLabelAt(window, labelTemplate, "Toggle design mode", 16, 52, 200);
            AddLabelAt(window, labelTemplate, "Enter or leave placement", 16, 91, 200);
            AddLabelAt(window, labelTemplate, "Add to selection", 16, 130, 200);
            AddLabelAt(window, labelTemplate, "Remove from selection", 16, 169, 200);
            toggleText = Button(window, template, 227, 47, 218, () => { capture = 1; UpdateLabels(); });
            placeText = Button(window, template, 227, 86, 218, () => { capture = 2; UpdateLabels(); });
            addText = Button(window, template, 227, 125, 218, () => { add = Next(add, remove); UpdateLabels(); });
            removeText = Button(window, template, 227, 164, 218, () => { remove = Next(remove, add); UpdateLabels(); });
            AddLabelAt(window, labelTemplate, "Maximum selection tiles", 16, 208, 205);
            Button(window, template, 227, 203, 45, () => { maxCells = Mathf.Max(64, maxCells / 2); UpdateLabels(); }).SetText("−");
            var limit = AddLabelAt(window, labelTemplate, "", 285, 208, 95);
            limit.alignment = TMPro.TextAlignmentOptions.Top;
            maxTilesLabel = limit;
            Button(window, template, 400, 203, 45, () => { maxCells = Mathf.Min(1024, maxCells * 2); UpdateLabels(); }).SetText("+");
            Button(window, template, 16, 246, 123, Close).SetText("Cancel");
            Button(window, template, 147, 246, 130, () =>
            {
                toggleKey = KeyCode.M; toggleMods = DefaultToggleMods;
                placeKey = KeyCode.CapsLock; placeMods = EventModifiers.None;
                add = 0; remove = 1; capture = 0;
                maxCells = 256;
                UpdateLabels();
            }).SetText("Reset to defaults");
            Button(window, template, 322, 246, 123, Save).SetText("OK");
            UpdateLabels();
        }

        private static int Next(int current, int other)
        {
            int next = (current + 1) % ModifierNames.Length;
            return next == other ? (next + 1) % ModifierNames.Length : next;
        }

        private void UpdateLabels()
        {
            toggleText.SetText(capture == 1 ? "Press a shortcut…" : ChordLabel(toggleKey, toggleMods));
            placeText.SetText(capture == 2 ? "Press a shortcut…" : ChordLabel(placeKey, placeMods));
            addText.SetText(ModifierNames[add]);
            removeText.SetText(ModifierNames[remove]);
            maxTilesLabel.SetText(maxCells.ToString());
        }

        private static TMPro.TMP_Text AddLabelAt(Transform parent, LocText template, string text, float x, float y, float width)
        {
            var label = MoveHud.Label(parent, template, text, 17);
            MoveHud.Dock((RectTransform)label.transform, Vector2.up, new Vector2(x, -y), new Vector2(width, 27));
            return label;
        }

        private static LocText Button(Transform parent, KButton template, float x, float y, float width, System.Action click)
        {
            var button = Object.Instantiate(template, parent);
            MoveHud.Dock((RectTransform)button.transform, Vector2.up, new Vector2(x, -y), new Vector2(width, 32));
            button.ClearOnClick();
            button.ClearOnPointerEvents();
            button.onClick += click;
            return button.GetComponentInChildren<LocText>();
        }

        private void OnGUI()
        {
            // Canvas controls own all rendering. Read Unity's key event here
            // only while assigning a shortcut, including keys ONI doesn't bind.
            if (backdrop == null || capture == 0 || Event.current.type != EventType.KeyDown)
                return;
            var e = Event.current;
            if (e.keyCode == KeyCode.Escape)
                capture = 0;
            else if (e.keyCode != KeyCode.None && !IsModifier(e.keyCode))
            {
                var modifiers = e.modifiers & ChordMask;
                if (capture == 1 && (e.keyCode != placeKey || modifiers != placeMods))
                {
                    toggleKey = e.keyCode;
                    toggleMods = modifiers;
                    capture = 0;
                }
                else if (capture == 2 && (e.keyCode != toggleKey || modifiers != toggleMods))
                {
                    placeKey = e.keyCode;
                    placeMods = modifiers;
                    capture = 0;
                }
            }
            e.Use();
            UpdateLabels();
        }

        private void Save()
        {
            PlayerPrefs.SetInt(KeyPref, (int)toggleKey);
            PlayerPrefs.SetInt(ModPref, (int)toggleMods);
            PlayerPrefs.SetInt(PlaceKeyPref, (int)placeKey);
            PlayerPrefs.SetInt(PlaceModPref, (int)placeMods);
            PlayerPrefs.SetInt(AddPref, add);
            PlayerPrefs.SetInt(RemovePref, remove);
            PlayerPrefs.SetInt(MaxCellsPref, maxCells);
            PlayerPrefs.Save();
            Close();
        }

        private void Close()
        {
            if (backdrop != null)
            {
                backdrop.gameObject.SetActive(false);
                Destroy(backdrop.gameObject);
                backdrop = null;
            }
            capture = 0;
        }

        private void OnDisable() => Close();

        private static bool IsModifier(KeyCode key) =>
            key == KeyCode.LeftControl || key == KeyCode.RightControl ||
            key == KeyCode.LeftShift || key == KeyCode.RightShift ||
            key == KeyCode.LeftAlt || key == KeyCode.RightAlt ||
            key == KeyCode.LeftCommand || key == KeyCode.RightCommand ||
            key == KeyCode.LeftWindows || key == KeyCode.RightWindows;
    }
}
