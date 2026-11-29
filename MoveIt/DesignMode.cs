using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEventSystem = UnityEngine.EventSystems.EventSystem;

namespace MoveIt
{
    public sealed class DesignMode : MonoBehaviour
    {
        internal static DesignMode Active { get; private set; }

        private SpeedControlScreen pauseOwner;
        private int world;
        private Vector2Int? dragStart;
        private readonly HashSet<Vector2Int> selected = new HashSet<Vector2Int>();
        private MoveSelection selection;
        private MoveSelection draft;
        private SelectionEdit edit;
        private enum SelectionEdit { Replace, Add, Remove }
        private string message;
        private bool committing;
        private bool interrupted;
        private bool ownsPause;
        private MoveSelection undo;

        private MoveHud hud;
        private bool previousGrid;
        private static readonly HarmonyLib.AccessTools.FieldRef<GridCompositor, bool> MajorGrid =
            HarmonyLib.AccessTools.FieldRefAccess<GridCompositor, bool>("onMajor");

        internal void ToggleMode()
        {
            if (committing)
                return;
            if (Active == this)
                End();
            else
                Activate();
        }

        internal void TogglePlacement()
        {
            if (Active != this || interrupted || committing || (dragStart != null && Input.GetMouseButton(0)))
                return;
            if (selection != null)
            {
                selection.ClearGhosts();
                selection = null;
                return;
            }
            dragStart = null;
            StartPlacement();
        }

        internal void ClearSelection()
        {
            if (committing)
                return;
            selection?.ClearGhosts();
            selection = null;
            undo = null;
            draft = null;
            selected.Clear();
            message = null;
            dragStart = null;
        }

        internal void BeginItem(BuildingComplete building)
        {
            if (committing || building == null || building.PlacementCells == null)
                return;
            if (Active == this)
                ClearSelection();
            else
                Activate();
            if (Active != this)
                return;
            var footprint = new HashSet<Vector2Int>(building.PlacementCells
                .Where(Grid.IsValidCell).Select(MoveSelection.Position));
            selected.UnionWith(footprint);
            MoveSelection.TryCapture(footprint, world, out selection, out message, building);
        }

        private static void Activate()
        {
            var player = PlayerController.Instance;
            var tool = player?.GetComponentInChildren<MoveInterfaceTool>(true);
            if (tool != null)
                player.ActivateTool(tool);
        }

        internal void Begin()
        {
            var speed = SpeedControlScreen.Instance;
            if (speed == null || ClusterManager.Instance == null || PlayerController.Instance == null || SelectTool.Instance == null)
                return;

            if (Active == this || committing)
                return;
            // ONI counts pause requests. Acquire and release our own request so
            // a colony that was already paused can remain paused after a move.
            world = ClusterManager.Instance.activeWorldId;
            ownsPause = !speed.IsPaused;
            if (ownsPause)
                speed.Pause(false, false);
            pauseOwner = speed;
            Active = this;
            var grid = GridCompositor.Instance;
            if (grid != null)
            {
                // Artorp's Planning Tool demonstrated using GridCompositor for map tools.
                previousGrid = MajorGrid(grid);
                grid.ToggleMajor(true);
            }
            message = null;
            interrupted = false;
        }

        private void End()
        {
            ToolClosed();
            if (PlayerController.Instance?.ActiveTool is MoveInterfaceTool && SelectTool.Instance != null)
                PlayerController.Instance.ActivateTool(SelectTool.Instance);
        }

        internal void ToolClosed()
        {
            if (Active != this)
                return;
            Active = null;
            undo = null;
            selection?.ClearGhosts();
            ClearSelection();
            if (GridCompositor.Instance != null)
                GridCompositor.Instance.ToggleMajor(previousGrid);
            // A paste can yield while ONI unregisters its buildings. Keep our pause
            // until the transaction has finished even if the player switches tools.
            if (!committing)
                ReleasePause();
        }

        private void ReleasePause()
        {
            var speed = pauseOwner;
            pauseOwner = null;
            if (ownsPause && speed != null && speed.IsPaused &&
                Game.Instance != null && gameObject.activeInHierarchy)
                speed.Unpause(false);
        }

        private void OnDestroy()
        {
            hud?.Destroy();
            selection?.ClearGhosts();
            if (Active == this)
                Active = null;
        }

        private void LateUpdate()
        {
            if (hud == null && ToolMenu.Instance != null)
                hud = new MoveHud(ToolMenu.Instance, this);

            bool active = Active == this;
            if (active && selection != null && !committing && !IsPauseMenuOpen() && TryGetCursor(out var cursor))
            {
                var origin = selection.DestinationOrigin(cursor);
                bool valid = selection.ValidateDestination(origin, out var reason);
                validPreview = valid;
                selection.UpdateGhosts(origin, valid);
                message = valid ? null : reason;
            }
            var current = selection ?? draft;
            hud?.Update(active && !IsPauseMenuOpen(), selection != null, undo != null && !committing,
                message ?? (selection == null ? "Select cells, then Place (" + ShortcutOptions.PlaceLabel + ")" :
                    "Click to place  ·  Right-click to cancel"),
                current?.DescribeSelection() ?? "Testing: no material cost.");
        }

        private void Update()
        {
            if (committing)
                return;
            if (Application.isFocused && ShortcutOptions.Pressed() &&
                (UnityEventSystem.current == null || UnityEventSystem.current.currentSelectedGameObject == null ||
                 UnityEventSystem.current.currentSelectedGameObject.GetComponentInParent<TMPro.TMP_InputField>() == null))
            {
                if (Active == this)
                    End();
                else if (!IsPauseMenuOpen())
                    Activate();
            }

            if (Active != this)
                return;

            // A world switch or an external resume invalidates the paused
            // snapshot. Require a new selection instead of applying stale data.
            if (ClusterManager.Instance == null || ClusterManager.Instance.activeWorldId != world ||
                pauseOwner == null || !pauseOwner.IsPaused)
            {
                if (pauseOwner != null && !pauseOwner.IsPaused)
                    pauseOwner = null;
                End();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                End();
                return;
            }

            if (undo != null && Input.GetKeyDown(KeyCode.Z) &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
                Undo();

            if (ShortcutOptions.PlacementPressed() || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                TogglePlacement();

        }

        internal bool HandleMapInput(KButtonEvent e, bool pressed)
        {
            bool mouse = e.IsAction(Action.MouseLeft) || e.IsAction(Action.ShiftMouseLeft) ||
                e.IsAction(Action.MouseRight);
            if (mouse && hud?.ContainsPointer() == true)
            {
                if (!pressed)
                    dragStart = null;
                e.Consumed = true;
                return true;
            }
            if (Active != this)
                return false;

            if (e.IsAction(Action.Escape) && pressed)
            {
                e.Consumed = true;
                if (!committing)
                    End();
                return true;
            }

            if (!mouse)
                return false;

            // Suppress the normal select/build tools while the modal map tool
            // owns these gestures. Unity's HUD still receives its own UI events.
            e.Consumed = true;
            if (committing || interrupted || IsPauseMenuOpen())
                return true;

            if (pressed && PointerOverHud())
                undo = null;

            if (e.IsAction(Action.MouseRight))
            {
                if (pressed && !PointerOverHud())
                    End();
                return true;
            }

            if (PointerOverHud() || !TryGetCursor(out var cursor))
            {
                if (!pressed)
                    dragStart = null;
                return true;
            }

            if (selection != null)
            {
                if (pressed)
                    Paste(cursor);
            }
            else if (pressed)
            {
                undo = null;
                dragStart = cursor;
                edit = ShortcutOptions.RemoveHeld ? SelectionEdit.Remove :
                    ShortcutOptions.AddHeld ? SelectionEdit.Add : SelectionEdit.Replace;
                message = null;
            }
            else if (dragStart.HasValue)
            {
                var area = Bounds(dragStart.Value, cursor);
                dragStart = null;
                EditSelection(area);
            }

            return true;
        }

        private void EditSelection(RectInt area)
        {
            if ((long)area.width * area.height > MoveSelection.MaxCells)
            {
                message = $"Select at most {MoveSelection.MaxCells:N0} cells.";
                return;
            }

            var edited = new HashSet<Vector2Int>();
            foreach (var cell in area.allPositionsWithin)
                edited.Add(cell);

            // Capture the whole footprint of every building touched by a drag.
            // Expanding to another occupied cell can discover a second layer,
            // such as an intersecting pipe bridge or multi-cell wall decoration.
            var pending = new Queue<Vector2Int>(edited);
            var visitedBuildings = new HashSet<BuildingComplete>();
            while (pending.Count > 0 && edited.Count <= MoveSelection.MaxCells)
                foreach (var building in MoveSelection.BuildingsAt(pending.Dequeue(), world))
                    if (visitedBuildings.Add(building) && building.PlacementCells != null)
                        foreach (int occupied in building.PlacementCells)
                            if (Grid.IsValidCell(occupied))
                            {
                                var position = MoveSelection.Position(occupied);
                                if (edited.Add(position) && edit != SelectionEdit.Remove)
                                    pending.Enqueue(position);
                            }

            if (edited.Count > MoveSelection.MaxCells)
            {
                message = $"The complete building footprints exceed {MoveSelection.MaxCells:N0} cells.";
                return;
            }

            var next = edit == SelectionEdit.Replace ? edited : new HashSet<Vector2Int>(selected);
            if (edit == SelectionEdit.Add)
                next.UnionWith(edited);
            else if (edit == SelectionEdit.Remove)
                next.ExceptWith(edited);

            if (next.Count > MoveSelection.MaxCells)
            {
                message = $"Select at most {MoveSelection.MaxCells:N0} cells.";
                return;
            }

            selected.Clear();
            selected.UnionWith(next);
            draft = null;
            if (selected.Count > 0)
                MoveSelection.TryCapture(selected, world, out draft, out message);
        }

        private void StartPlacement()
        {
            if (MoveSelection.TryCapture(selected, world, out var captured, out message))
                selection = captured;
        }

        private void Paste(Vector2Int cursor)
        {
            committing = true;
            message = "Moving selection…";
            MoveSelection reverse = null;
            StartCoroutine(FinishPaste(selection.Paste(selection.DestinationOrigin(cursor), value => reverse = value),
                () => reverse));
        }

        internal void Undo()
        {
            if (Active != this || committing || pauseOwner?.IsPaused != true || undo == null)
                return;
            committing = true;
            message = "Undoing move…";
            StartCoroutine(FinishPaste(undo.Paste(undo.Area.position + undo.ReverseOffset), null));
        }

        private System.Collections.IEnumerator FinishPaste(IEnumerable<string> steps, Func<MoveSelection> getUndo)
        {
            using var operation = steps.GetEnumerator();
            string result = null;
            while (true)
            {
                try
                {
                    if (!operation.MoveNext())
                        break;
                    result = operation.Current;
                }
                catch (Exception error)
                {
                    Debug.LogWarning("Move It: " + error);
                    interrupted = true;
                    result = "Move interrupted. Inspect the colony before resuming.";
                }

                if (result != null)
                    break;
                yield return null;
            }

            committing = false;
            if (Active != this)
                ReleasePause();
            if (Active != this || interrupted || result == string.Empty)
                ClearSelection();
            if (result == string.Empty && Active == this)
                undo = getUndo?.Invoke();
            message = result == string.Empty
                ? undo != null ? "Move complete. Undo is available." : getUndo == null ? "Move undone." : "Move complete."
                : result;
        }

        private static bool TryGetCursor(out Vector2Int cursor)
        {
            cursor = default;
            var camera = Game.MainCamera;
            if (camera == null || !Application.isFocused)
                return false;
            int cell = Grid.PosToCell(PlayerController.GetCursorPos(KInputManager.GetMousePos()));
            if (!Grid.IsValidCell(cell))
                return false;
            cursor = MoveSelection.Position(cell);
            return true;
        }

        private bool PointerOverHud()
        {
            return hud?.ContainsPointer() == true ||
                (UnityEventSystem.current != null && UnityEventSystem.current.IsPointerOverGameObject());
        }

        private static bool IsPauseMenuOpen()
        {
            var menu = PauseScreen.Instance;
            return menu != null && menu.gameObject.activeInHierarchy;
        }

        private bool validPreview;

        private void OnGUI()
        {
            // Only world-space selection lines use IMGUI. All interactive
            // controls are part of the game's raycastable canvas.
            if (Active != this || IsPauseMenuOpen() || Event.current.type != EventType.Repaint)
                return;
            if (selection != null)
            {
                selection.DrawSource();
                if (TryGetCursor(out var destination))
                    selection.DrawPreview(selection.DestinationOrigin(destination), validPreview);
                return;
            }
            if (draft != null)
                draft.DrawSource();
            else
                foreach (var cell in selected)
                    DrawArea(new RectInt(cell, Vector2Int.one), new Color(0.35f, 0.8f, 1f, 0.75f), 0.20f);
            if (dragStart.HasValue && TryGetCursor(out var cursor))
                DrawArea(Bounds(dragStart.Value, cursor),
                    ShortcutOptions.RemoveHeld ? new Color(1f, 0.45f, 0.4f) : new Color(0.35f, 0.8f, 1f), 0.18f);
        }

        private static RectInt Bounds(Vector2Int first, Vector2Int last)
        {
            return new RectInt(Vector2Int.Min(first, last),
                Vector2Int.Max(first, last) - Vector2Int.Min(first, last) + Vector2Int.one);
        }

        internal static void DrawArea(RectInt area, Color color, float fill = 0f)
        {
            var camera = Game.MainCamera;
            if (camera == null || Event.current.type != EventType.Repaint)
                return;

            var lower = camera.WorldToScreenPoint(new Vector3(area.xMin, area.yMin));
            var upper = camera.WorldToScreenPoint(new Vector3(area.xMax, area.yMax));
            var rect = Rect.MinMaxRect(lower.x, Screen.height - upper.y, upper.x, Screen.height - lower.y);
            var previous = GUI.color;
            if (fill > 0f)
            {
                GUI.color = new Color(color.r, color.g, color.b, fill);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
            }
            GUI.color = color;
            const float line = 1.5f;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, line), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - line, rect.width, line), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, line, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.xMax - line, rect.y, line, rect.height), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
