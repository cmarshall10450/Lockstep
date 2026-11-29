using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// An overhead crane: the trolley runs along its rail between two points, pausing at each end
    /// to lower and raise its hook.
    /// </summary>
    public sealed class Crane : MonoBehaviour
    {
        public Transform Trolley;
        [Tooltip("Hangs from the trolley; moved down by Drop at each end.")]
        public Transform Hook;
        [Tooltip("Scaled in Y to reach the hook (a unit-height cable).")]
        public Transform Cable;
        public float From = -3f, To = 3f;
        public float Speed = 0.5f;
        public float Drop = 0.6f;
        public float HookRest = 0.3f;
        public float Pause = 2.5f;

        float t;

        void Update()
        {
            if (Trolley == null) return;
            t += Time.deltaTime;
            float travel = Mathf.Abs(To - From) / Mathf.Max(0.01f, Speed);
            float cycle = 2f * (travel + Pause);
            float c = Mathf.Repeat(t, cycle);

            float x, lower = 0f;
            if (c < travel) x = Mathf.Lerp(From, To, Mathf.SmoothStep(0f, 1f, c / travel));
            else if (c < travel + Pause) { x = To; lower = Mathf.Sin((c - travel) / Pause * Mathf.PI); }
            else if (c < 2f * travel + Pause) x = Mathf.Lerp(To, From, Mathf.SmoothStep(0f, 1f, (c - travel - Pause) / travel));
            else { x = From; lower = Mathf.Sin((c - 2f * travel - Pause) / Pause * Mathf.PI); }

            Vector3 p = Trolley.localPosition;
            Trolley.localPosition = new Vector3(x, p.y, p.z);
            float length = HookRest + lower * Drop;
            if (Hook != null) Hook.localPosition = new Vector3(0f, -length, 0f);
            if (Cable != null) Cable.localScale = new Vector3(1f, length, 1f);
        }
    }
}
