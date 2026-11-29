using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Lockstep.View
{
    /// <summary>
    /// Orthographic camera orbiting a point on the factory floor. It starts fitted to the board
    /// (inside the screen area the UI leaves free) and keeps refitting, e.g. when the window is
    /// resized, until the player moves it; <see cref="ResetView"/> goes back to that.
    /// The player can pan, rotate (yaw and pitch) and zoom towards the cursor; every move is
    /// smoothed.
    /// </summary>
    public sealed class BoardCamera
    {
        public const float DefaultPitch = 50f;
        public const float DefaultYaw = -22f;
        const float MinPitch = 22f, MaxPitch = 88f;
        const float Distance = 40f;
        const float Margin = 1.12f;

        readonly Camera cam;

        // Where the camera is heading, and where it is now.
        Vector3 pivot, pivotNow;
        float yaw = DefaultYaw, yawNow = DefaultYaw;
        float pitch = DefaultPitch, pitchNow = DefaultPitch;
        float size = 5f, sizeNow = 5f;
        float fitSize = 5f;
        bool placed;

        /// <summary>True until the player moves the camera; while true it keeps the board fitted.</summary>
        public bool Auto { get; private set; } = true;

        public Camera Camera => cam;

        public BoardCamera(Camera camera, Color background)
        {
            cam = camera;
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 200f;
            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
        }

        /// <summary>Back to the fitted view of the board from the default angle.</summary>
        public void ResetView()
        {
            Auto = true;
            yaw = DefaultYaw;
            pitch = DefaultPitch;
        }

        /// <summary>Moves the view by a screen-space drag, keeping the floor under the cursor.</summary>
        public void Pan(Vector2 screenDelta)
        {
            TakeControl();
            float worldPerPixel = 2f * size / Screen.height;
            Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
            // Dragging up moves the view along the floor, foreshortened by the pitch.
            Vector3 move = flat * new Vector3(screenDelta.x, 0f, screenDelta.y / Mathf.Sin(pitch * Mathf.Deg2Rad)) * worldPerPixel;
            pivot -= move;
        }

        /// <summary>Turns around the point at the centre of the screen.</summary>
        public void Rotate(float yawDegrees, float pitchDegrees)
        {
            TakeControl();
            yaw += yawDegrees;
            pitch = Mathf.Clamp(pitch + pitchDegrees, MinPitch, MaxPitch);
        }

        /// <summary>Zooms by <paramref name="steps"/> (positive is closer), towards a screen point.</summary>
        public void Zoom(float steps, Vector2 screenPoint)
        {
            TakeControl();
            Vector3? before = FloorPoint(screenPoint, pivot, yaw, pitch, size);
            size = Mathf.Clamp(size * Mathf.Exp(-steps * 0.12f), fitSize * 0.25f, fitSize * 2.5f);
            Vector3? after = FloorPoint(screenPoint, pivot, yaw, pitch, size);
            if (before.HasValue && after.HasValue) pivot += before.Value - after.Value;
        }

        void TakeControl()
        {
            if (!Auto) return;
            Auto = false;
            // Re-centre the pivot on the floor point at the middle of the screen, so turning
            // orbits what the player is looking at.
            Vector3? centre = FloorPoint(new Vector2(Screen.width / 2f, Screen.height / 2f), pivot, yaw, pitch, size);
            if (centre.HasValue)
            {
                pivot = centre.Value;
                pivotNow = pivot;
            }
        }

        /// <param name="board">World bounds of the board, for fitting.</param>
        /// <param name="free">Screen-pixel rectangle (origin bottom-left) the fitted board should fill.</param>
        /// <param name="snap">Jump straight to the target instead of easing (level load).</param>
        public void Update(Bounds board, Rect free, float deltaTime, bool snap)
        {
            if (free.width < 10f || free.height < 10f) free = new Rect(0, 0, Screen.width, Screen.height);
            Fit(board, free, Quaternion.Euler(DefaultPitch, DefaultYaw, 0f), out float fit, out Vector3 fitPivot);
            fitSize = fit;
            if (Auto)
            {
                size = fit;
                pivot = fitPivot;
            }

            if (!placed || snap)
            {
                pivotNow = pivot; yawNow = yaw; pitchNow = pitch; sizeNow = size;
                placed = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-deltaTime * 12f);
                pivotNow = Vector3.Lerp(pivotNow, pivot, t);
                yawNow = Mathf.LerpAngle(yawNow, yaw, t);
                pitchNow = Mathf.Lerp(pitchNow, pitch, t);
                sizeNow = Mathf.Lerp(sizeNow, size, t);
            }

            Quaternion rot = Quaternion.Euler(pitchNow, yawNow, 0f);
            cam.orthographicSize = sizeNow;
            cam.transform.SetPositionAndRotation(pivotNow - rot * Vector3.forward * Distance, rot);
        }

        /// <summary>The size and pivot that put the whole board inside <paramref name="free"/>.</summary>
        static void Fit(Bounds board, Rect free, Quaternion rot, out float fitSize, out Vector3 fitPivot)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, 0f), max = new Vector3(float.MinValue, float.MinValue, 0f);
            Vector3 e = board.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                Vector3 local = inv * corner;
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }
            float w = max.x - min.x, h = max.y - min.y, sh = Screen.height;
            fitSize = Mathf.Max(h * sh / (2f * free.height), w * sh / (2f * free.width)) * Margin;
            float worldPerPixel = 2f * fitSize / sh;

            // Centre the board in the free area rather than in the screen.
            Vector2 pixelOffset = free.center - new Vector2(Screen.width / 2f, sh / 2f);
            var centreLocal = new Vector3((min.x + max.x) / 2f, (min.y + max.y) / 2f, 0f);
            Vector3 camLocal = centreLocal - new Vector3(pixelOffset.x * worldPerPixel, pixelOffset.y * worldPerPixel, 0f);
            fitPivot = board.center + rot * camLocal;
        }

        /// <summary>Where a screen point's view ray meets the floor (y = 0) for a given camera state.</summary>
        static Vector3? FloorPoint(Vector2 screen, Vector3 pivot, float yaw, float pitch, float size)
        {
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            float worldPerPixel = 2f * size / Screen.height;
            Vector3 origin = pivot - rot * Vector3.forward * Distance
                             + rot * new Vector3((screen.x - Screen.width / 2f) * worldPerPixel, (screen.y - Screen.height / 2f) * worldPerPixel, 0f);
            Vector3 dir = rot * Vector3.forward;
            if (Mathf.Abs(dir.y) < 1e-4f) return null;
            float t = -origin.y / dir.y;
            return origin + dir * t;
        }
    }
}
