using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MoveIt
{
    // Reuse ONI's tool button prefab, as Planning Tool does for its brush menu.
    // Every visible control has a graphic raycast target on the game HUD.
    internal sealed class MoveHud
    {
        private readonly RectTransform toolbar;
        private readonly TMP_Text status;
        private readonly TMP_Text materials;
        private readonly Button place;
        private readonly Button undo;
        private static Sprite moveIcon;

        internal MoveHud(ToolMenu menu, DesignMode controller)
        {
            var nativePanel = menu.toolParameterMenu != null
                ? (RectTransform)menu.toolParameterMenu.transform : (RectTransform)menu.transform;
            var parent = nativePanel == (RectTransform)menu.transform ? nativePanel : (RectTransform)nativePanel.parent;
            var template = nativePanel.GetComponentInChildren<LocText>(true);
            toolbar = Panel(parent, "Move It panel", new Color32(62, 62, 68, 255));
            var nativeAnchor = nativePanel == parent ? Vector2.right : nativePanel.anchorMin;
            Dock(toolbar, nativeAnchor, nativePanel == parent ? new Vector2(-16, 110) : nativePanel.anchoredPosition,
                new Vector2(218, 238));
            toolbar.pivot = new Vector2(1f, 0f);

            var header = Panel(toolbar, "Header", new Color32(123, 61, 91, 255));
            Dock(header, Vector2.up, Vector2.zero, new Vector2(218, 30));
            var heading = AddText(header, template, "Move It", 0, 5, 218, 24);
            heading.alignment = TextAlignmentOptions.Top;

            status = AddText(toolbar, template, string.Empty, 10, 36, 198, 55);
            materials = AddText(toolbar, template, string.Empty, 10, 91, 198, 29);

            place = AddButton(toolbar, template, "Place", 121, controller.TogglePlacement);
            undo = AddButton(toolbar, template, "Undo  (Ctrl+Z)", 148, controller.Undo);
            AddButton(toolbar, template, "Clear selection", 175, controller.ClearSelection);
            AddButton(toolbar, template, "Exit", 202, controller.ToggleMode);
            toolbar.gameObject.SetActive(false);
        }

        internal void Update(bool shown, bool placing, bool canUndo, string message, string details)
        {
            toolbar.gameObject.SetActive(shown);
            place.GetComponentInChildren<TMP_Text>().SetText(placing ? "Back to selection" : "Place");
            undo.interactable = canUndo;
            undo.GetComponentInChildren<TMP_Text>().alpha = canUndo ? 1f : 0.5f;
            if (status.text != message)
                status.SetText(message);
            if (materials.text != details)
                materials.SetText(details);
        }

        internal bool ContainsPointer()
        {
            if (!toolbar || !toolbar.gameObject.activeInHierarchy)
                return false;
            var canvas = toolbar.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(toolbar, Input.mousePosition, camera);
        }

        internal void Destroy()
        {
            if (toolbar != null)
                Object.Destroy(toolbar.gameObject);
        }

        internal static Sprite GetIcon()
        {
            if (moveIcon != null)
                return moveIcon;
            using var input = typeof(MoveHud).Assembly.GetManifestResourceStream("MoveIt.MoveTool.png");
            using var buffer = new System.IO.MemoryStream();
            input.CopyTo(buffer);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.LoadImage(buffer.ToArray(), true);
            moveIcon = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f));
            moveIcon.name = "MoveIt_MoveGlyph";
            return moveIcon;
        }

        private static TMP_Text AddText(RectTransform parent, LocText template, string text,
            float x, float top, float width, float height)
        {
            var label = Label(parent, template, text, template == null ? 15 : Mathf.RoundToInt(template.fontSize));
            Dock((RectTransform)label.transform, Vector2.up, new Vector2(x, -top), new Vector2(width, height));
            return label;
        }

        private static Button AddButton(RectTransform panel, LocText template, string text, float top, System.Action action)
        {
            var row = Panel(panel, text, new Color32(123, 61, 91, 255));
            Dock(row, Vector2.up, new Vector2(8, -top), new Vector2(202, 24));
            var label = AddText(row, template, text, 2, 0, 198, 24);
            label.alignment = TextAlignmentOptions.Center;
            var button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = row.GetComponent<Image>();
            button.onClick.AddListener(() => action());
            return button;
        }

        internal static RectTransform Rect(Transform parent, string name)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        internal static RectTransform Panel(Transform parent, string name, Color color)
        {
            var rect = Rect(parent, name);
            rect.gameObject.AddComponent<Image>().color = color;
            return rect;
        }

        internal static TMP_Text Label(Transform parent, TMP_Text template, string text, int size)
        {
            var rect = Rect(parent, text);
            // These labels display text supplied at runtime. LocText.Awake
            // expects a localization key from a prefab and runs during AddComponent.
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (template != null)
                label.font = template.font;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.raycastTarget = false;
            label.SetText(text);
            return label;
        }

        internal static void Dock(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;
        }
    }
}
