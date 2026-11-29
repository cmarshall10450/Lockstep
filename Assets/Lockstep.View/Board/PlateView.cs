using UnityEngine;

namespace Lockstep.View
{
    /// <summary>A pressure plate: the pad sinks and the corner lamps light while a robot stands on it.</summary>
    public sealed class PlateView : MonoBehaviour
    {
        public Transform Pad;
        public float Sink = 0.012f;
        public Renderer Lamps;
        public int LampSlot;
        [ColorUsage(false, true)] public Color LampOn = new Color(3.2f, 1.6f, 0.15f);
        [ColorUsage(false, true)] public Color LampOff = new Color(0.15f, 0.08f, 0.01f);

        Glow glow;
        Vector3 rest;
        bool init;

        public void SetPressed(float pressed)
        {
            if (Pad != null)
            {
                if (!init) { rest = Pad.localPosition; init = true; }
                Pad.localPosition = rest + Vector3.down * Sink * Mathf.Clamp01(pressed);
            }
            glow.Set(Lamps, LampSlot, pressed > 0.5f ? LampOn : LampOff);
        }
    }
}
