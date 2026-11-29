using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// An assembler: a ram that pumps while it works, a lamp (amber working, green done), and the
    /// spots where parts and the finished crate sit.
    /// </summary>
    public sealed class AssemblerView : MonoBehaviour
    {
        public Transform Head;
        public float HeadUp = 0.8f;
        public float HeadDown = 0.7f;
        public Renderer Lamp;
        public int LampSlot;
        [Tooltip("Top of the output tray, local Y.")]
        public float ProductHeight = 0.46f;
        [Tooltip("How far out from the centre a part sits in its bay, and how high.")]
        public float BayReach = 0.33f;
        public float BayHeight = 0.12f;
        [ColorUsage(false, true)] public Color LampIdle = new Color(0.15f, 0.3f, 0.4f);
        [ColorUsage(false, true)] public Color LampWorking = new Color(3.2f, 1.6f, 0.15f);
        [ColorUsage(false, true)] public Color LampDone = new Color(0.4f, 2.8f, 0.9f);

        Glow glow;

        /// <param name="progress">0..1 through the work, or below 0 when not working.</param>
        public void Set(float progress, bool done)
        {
            float y = HeadUp;
            if (progress >= 0f)
            {
                // Three strokes over the job.
                float stroke = Mathf.Repeat(progress * 3f, 1f);
                y = Mathf.Lerp(HeadUp, HeadDown, stroke < 0.35f ? stroke / 0.35f : 1f - (stroke - 0.35f) / 0.65f);
            }
            if (Head != null) Head.localPosition = new Vector3(0f, y, 0f);
            glow.Set(Lamp, LampSlot, progress >= 0f ? LampWorking : done ? LampDone : LampIdle);
        }

        /// <summary>World spot for a part loaded from <paramref name="side"/> (a grid direction as a world vector).</summary>
        public Vector3 BayPosition(Vector3 side) => transform.position + side * BayReach + Vector3.up * BayHeight;

        public Vector3 ProductPosition => transform.position + Vector3.up * ProductHeight;
    }
}
