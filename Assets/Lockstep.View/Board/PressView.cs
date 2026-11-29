using UnityEngine;

namespace Lockstep.View
{
    /// <summary>A stamping press: the ram's height, and a warning lamp that flashes before it comes down.</summary>
    public sealed class PressView : MonoBehaviour
    {
        public Transform Ram;
        [Tooltip("Unit-length rod hanging from the beam, stretched to the top of the ram.")]
        public Transform Rod;
        public float RamTop = 0.18f;
        public float Up = 0.64f;
        public float Down = 0.035f;
        public Renderer Lamp;
        public int LampSlot;
        [ColorUsage(false, true)] public Color LampWarn = new Color(3.4f, 0.3f, 0.18f);
        [ColorUsage(false, true)] public Color LampIdle = new Color(0.25f, 0.03f, 0.02f);

        Glow glow;

        /// <param name="height">1 up, 0 down.</param>
        /// <param name="warning">The press is about to come down, or is down.</param>
        public void Set(float height, bool warning)
        {
            float y = Mathf.Lerp(Down, Up, Mathf.Clamp01(height));
            if (Ram != null) Ram.localPosition = new Vector3(0f, y, 0f);
            if (Rod != null) Rod.localScale = new Vector3(1f, Mathf.Max(0.01f, Rod.localPosition.y - y - RamTop), 1f);
            bool on = warning && Mathf.Repeat(Time.unscaledTime * 6f, 1f) < 0.6f;
            glow.Set(Lamp, LampSlot, on ? LampWarn : LampIdle);
        }
    }
}
