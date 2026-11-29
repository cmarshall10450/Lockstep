using System;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Mouse and keyboard on the 3D view: drag to pan, right-drag to rotate, wheel to zoom,
    /// WASD to pan and Q/E to turn, F to reset, and a click on a robot to open its code.
    /// Input that starts over the UI, or while the player is typing, is left alone.
    /// </summary>
    public sealed class BoardInput
    {
        const float DragThreshold = 6f;
        const float KeyPanSpeed = 900f;   // screen pixels per second
        const float KeyTurnSpeed = 90f;   // degrees per second
        const float ClickRadius = 34f;    // pixels around a robot's badge that count as clicking it

        readonly BoardCamera camera;
        readonly BoardView board;
        readonly GameUI ui;

        public event Action<int> RobotClicked;

        Vector2 downAt;
        Vector2 last;
        bool leftDown, rightDown, dragging;

        public BoardInput(BoardCamera camera, BoardView board, GameUI ui)
        {
            this.camera = camera;
            this.board = board;
            this.ui = ui;
        }

        public void Update(float deltaTime)
        {
            Vector2 mouse = Input.mousePosition;
            bool overUi = ui.IsPointerOverUI(mouse);

            // Left button: a drag pans, a click picks a robot.
            if (Input.GetMouseButtonDown(0) && !overUi)
            {
                leftDown = true;
                dragging = false;
                downAt = last = mouse;
            }
            if (leftDown && Input.GetMouseButton(0))
            {
                if (!dragging && (mouse - downAt).sqrMagnitude > DragThreshold * DragThreshold) dragging = true;
                if (dragging) camera.Pan(mouse - last);
                last = mouse;
            }
            if (leftDown && Input.GetMouseButtonUp(0))
            {
                if (!dragging) Pick(mouse);
                leftDown = dragging = false;
            }

            // Right (or middle) button: rotate.
            if ((Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) && !overUi)
            {
                rightDown = true;
                last = mouse;
            }
            if (rightDown && (Input.GetMouseButton(1) || Input.GetMouseButton(2)))
            {
                Vector2 d = mouse - last;
                if (d.sqrMagnitude > 0f) camera.Rotate(d.x * 0.3f, -d.y * 0.2f);
                last = mouse;
            }
            if (rightDown && !Input.GetMouseButton(1) && !Input.GetMouseButton(2)) rightDown = false;

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f && !overUi) camera.Zoom(wheel, mouse);

            if (ui.IsTyping || ui.SettingsOpen) return;
            var pan = new Vector2(
                (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
            // Keys move the view, so the board goes the other way.
            if (pan.sqrMagnitude > 0f) camera.Pan(-pan.normalized * KeyPanSpeed * deltaTime);
            float turn = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            if (turn != 0f) camera.Rotate(turn * KeyTurnSpeed * deltaTime, 0f);
            if (Input.GetKeyDown(KeyCode.F)) camera.ResetView();
        }

        /// <summary>A robot under the cursor: its body (raycast), or near its number badge.</summary>
        void Pick(Vector2 mouse)
        {
            Ray ray = camera.Camera.ScreenPointToRay(mouse);
            if (Physics.Raycast(ray, out RaycastHit hit, 500f))
            {
                RobotView robot = hit.collider.GetComponentInParent<RobotView>();
                int index = robot != null ? board.IndexOf(robot) : -1;
                if (index >= 0)
                {
                    RobotClicked?.Invoke(index);
                    return;
                }
            }

            // The number badge floats above the robot, so clicking it counts too.
            float best = ClickRadius * Screen.height / 1080f;
            int nearest = -1;
            for (int r = 0; r < board.RobotCount; r++)
            {
                Vector3 s = camera.Camera.WorldToScreenPoint(board.RobotBadge(r));
                float d = Vector2.Distance(mouse, s);
                if (s.z > 0f && d < best)
                {
                    best = d;
                    nearest = r;
                }
            }
            if (nearest >= 0) RobotClicked?.Invoke(nearest);
        }
    }
}
