using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Lockstep.View
{
    /// <summary>
    /// Orthographic three-quarter view of the board. The camera covers the whole screen, but the
    /// board is fitted into the screen area the UI leaves free (to the right of the side panel,
    /// above the timeline), so it is never hidden behind a panel.
    /// </summary>
    public sealed class BoardCamera
    {
        /// <summary>Looking down at this angle, from the south-south-west, so walls and robots read as solid.</summary>
        public float Pitch = 50f;
        public float Yaw = -22f;
        public float Margin = 1.12f;

        readonly Camera cam;
        float size;
        Vector3 position;
        bool placed;

        public Camera Camera => cam;

        public BoardCamera(Camera camera, Color background)
        {
            cam = camera;
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 200f;
            cam.transform.rotation = Quaternion.Euler(Pitch, Yaw, 0f);
            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
        }

        /// <param name="free">Screen-pixel rectangle (origin bottom-left) the board should fill.</param>
        public void Frame(Bounds board, Rect free, float deltaTime, bool snap)
        {
            if (free.width < 10f || free.height < 10f) free = new Rect(0, 0, Screen.width, Screen.height);
            Quaternion rot = Quaternion.Euler(Pitch, Yaw, 0f);
            Quaternion inv = Quaternion.Inverse(rot);

            // The board's extent as the camera sees it.
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, 0f), max = new Vector3(float.MinValue, float.MinValue, 0f);
            Vector3 e = board.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                Vector3 local = inv * corner;
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }
            float w = max.x - min.x, h = max.y - min.y;
            float sh = Screen.height;

            // Orthographic size is half the screen height in world units; fit both directions.
            float targetSize = Mathf.Max(h * sh / (2f * free.height), w * sh / (2f * free.width)) * Margin;
            float worldPerPixel = 2f * targetSize / sh;

            // Put the board's centre at the centre of the free area rather than of the screen.
            Vector2 pixelOffset = free.center - new Vector2(Screen.width / 2f, sh / 2f);
            var centreLocal = new Vector3((min.x + max.x) / 2f, (min.y + max.y) / 2f, 0f);
            Vector3 camLocal = centreLocal - new Vector3(pixelOffset.x * worldPerPixel, pixelOffset.y * worldPerPixel, 0f);
            Vector3 targetPos = board.center + rot * camLocal - rot * Vector3.forward * 40f;

            if (!placed || snap)
            {
                size = targetSize;
                position = targetPos;
                placed = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-deltaTime * 10f);
                size = Mathf.Lerp(size, targetSize, t);
                position = Vector3.Lerp(position, targetPos, t);
            }
            cam.orthographicSize = size;
            cam.transform.SetPositionAndRotation(position, rot);
        }
    }
}
