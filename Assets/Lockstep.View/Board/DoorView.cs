using UnityEngine;

namespace Lockstep.View
{
    /// <summary>A sliding door: the panel slides sideways into the wall to open.</summary>
    public sealed class DoorView : MonoBehaviour
    {
        public Transform Panel;
        public float Travel = 0.86f;
        public Renderer Lamp;
        public int LampSlot;
        [ColorUsage(false, true)] public Color LampOpen = new Color(0.4f, 2.6f, 0.8f);
        [ColorUsage(false, true)] public Color LampShut = new Color(2.6f, 0.25f, 0.15f);

        Glow glow;

        /// <summary>0 shut, 1 open.</summary>
        public void SetOpen(float openness)
        {
            if (Panel != null) Panel.localPosition = new Vector3(Travel * Mathf.Clamp01(openness), 0f, 0f);
            glow.Set(Lamp, LampSlot, openness > 0.5f ? LampOpen : LampShut);
        }
    }
}
