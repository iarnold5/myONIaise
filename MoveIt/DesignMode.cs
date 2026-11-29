using System;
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
        private MoveSelection selection;
        private string message;
        private bool committing;
        private bool interrupted;

        private static Rect ButtonRect => new Rect(Screen.width - 150, 115, 134, 32);
        private static Rect StatusRect => new Rect(Screen.width - 500, 153, 484, 62);

        private void Begin()
        {
            var speed = SpeedControlScreen.Instance;
            if (speed == null || ClusterManager.Instance == null || PlayerController.Instance == null || SelectTool.Instance == null)
                return;

            PlayerController.Instance.ActivateTool(SelectTool.Instance);
            // ONI counts pause requests. Acquire and release our own request so
            // a colony that was already paused can remain paused after a move.
            world = ClusterManager.Instance.activeWorldId;
            speed.Pause(false, false);
            pauseOwner = speed;
            Active = this;
            message = null;
            interrupted = false;
        }

        private void End()
        {
            Active = null;
            dragStart = null;
            selection = null;
            if (pauseOwner != null && Game.Instance != null && gameObject.activeInHierarchy)
                pauseOwner.Unpause(false);
            pauseOwner = null;
        }

        private void OnDestroy()
        {
            if (Active == this)
                Active = null;
        }

        private void Update()
        {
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
                End();
        }

        internal bool HandleMapInput(KButtonEvent e, bool pressed)
        {
            if (e.IsAction(Action.Escape) && pressed)
            {
                e.Consumed = true;
                End();
                return true;
            }

            if (!e.IsAction(Action.MouseLeft) && !e.IsAction(Action.MouseRight))
                return false;

            // Suppress the normal select/build tools while the modal map tool
            // owns these gestures. Unity's HUD still receives its own UI events.
            e.Consumed = true;
            if (committing || interrupted)
                return true;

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
                dragStart = cursor;
                message = null;
            }
            else if (dragStart.HasValue)
            {
                var area = Bounds(dragStart.Value, cursor);
                dragStart = null;
                MoveSelection.TryCapture(area, world, out selection, out message);
            }

            return true;
        }

        private void Paste(Vector2Int cursor)
        {
            committing = true;
            try
            {
                if (selection.TryPaste(cursor, out message))
                    End();
            }
            catch (Exception error)
            {
                // Never allow a second click to retry an interrupted commit.
                // Leave the game paused for inspection if an engine callback failed.
                Debug.LogException(error);
                selection = null;
                interrupted = true;
                message = "Move interrupted. Inspect the colony before resuming.";
            }
            finally
            {
                committing = false;
            }
        }

        private static bool TryGetCursor(out Vector2Int cursor)
        {
            cursor = default;
            var camera = Game.MainCamera;
            if (camera == null || !Application.isFocused)
                return false;
            var point = camera.ScreenToWorldPoint(Input.mousePosition);
            cursor = new Vector2Int(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.y));
            return true;
        }

        private static bool PointerOverHud()
        {
            var mouse = Input.mousePosition;
            var guiPoint = new Vector2(mouse.x, Screen.height - mouse.y);
            return ButtonRect.Contains(guiPoint) || StatusRect.Contains(guiPoint) ||
                (UnityEventSystem.current != null && UnityEventSystem.current.IsPointerOverGameObject());
        }

        private void OnGUI()
        {
            if (SpeedControlScreen.Instance == null || PlayerController.Instance == null)
                return;

            bool active = Active == this;
            if (GUI.Button(ButtonRect, active ? "Cancel Move It" : "Move It"))
            {
                if (active)
                    End();
                else
                    Begin();
                return;
            }

            if (!active)
                return;

            if (selection != null)
                DrawArea(selection.Area, new Color(0.4f, 0.7f, 1f, 0.25f));

            string status = message;
            if (TryGetCursor(out var cursor) && !PointerOverHud())
            {
                if (selection != null)
                {
                    bool valid = selection.ValidateDestination(cursor, out var reason);
                    status = valid ? "Click to paste. 20% material loss." : reason;
                    selection.DrawPreview(cursor, valid);
                }
                else if (dragStart.HasValue)
                {
                    DrawArea(Bounds(dragStart.Value, cursor), new Color(0.4f, 0.7f, 1f, 0.35f));
                }
            }

            GUI.Box(StatusRect, (status ?? (selection == null ? "Drag across the cells to move." :
                "Move the preview to the destination.")) + "\nRight-click or Esc to cancel.");
        }

        private static RectInt Bounds(Vector2Int first, Vector2Int last)
        {
            return new RectInt(Vector2Int.Min(first, last),
                Vector2Int.Max(first, last) - Vector2Int.Min(first, last) + Vector2Int.one);
        }

        internal static void DrawArea(RectInt area, Color color)
        {
            var camera = Game.MainCamera;
            if (camera == null || Event.current.type != EventType.Repaint)
                return;

            var lower = camera.WorldToScreenPoint(new Vector3(area.xMin, area.yMin));
            var upper = camera.WorldToScreenPoint(new Vector3(area.xMax, area.yMax));
            var rect = Rect.MinMaxRect(lower.x, Screen.height - upper.y, upper.x, Screen.height - lower.y);
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
