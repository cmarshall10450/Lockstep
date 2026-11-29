using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// The output bay: on each delivery its lift sinks with the crate into the floor and comes
    /// back up, and the lights round the bay flash.
    /// </summary>
    public sealed class DeliveryBay : MonoBehaviour
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public Transform Lift;
        public float Depth = 0.11f;
        public Renderer Lights;
        public int LightSlot;
        [ColorUsage(false, true)] public Color LightRest = new Color(0.5f, 1.0f, 2.8f);
        [ColorUsage(false, true)] public Color LightFlash = new Color(1.6f, 3.2f, 7f);

        const float Duration = 0.9f;
        MaterialPropertyBlock block;
        Vector3 liftRest;
        float since = Duration;
        Color shown;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            if (Lift != null) liftRest = Lift.localPosition;
        }

        /// <summary>0..1 through the current delivery, or 1 when idle.</summary>
        public float Progress => Mathf.Clamp01(since / Duration);

        /// <summary>How far down the lift is, world units below its rest height.</summary>
        public float Drop => Mathf.Sin(Progress * Mathf.PI) * Depth;

        public void Deliver() => since = 0f;

        public void ResetBay() => since = Duration;

        void Update()
        {
            since += Time.deltaTime;
            if (Lift != null) Lift.localPosition = liftRest + Vector3.down * Drop;
            float flash = since < Duration ? Mathf.Abs(Mathf.Sin(since * Mathf.PI * 4f)) * (1f - Progress) : 0f;
            Color target = Color.Lerp(LightRest, LightFlash, flash);
            if (Lights != null && target != shown)
            {
                shown = target;
                block.SetColor(EmissionColorId, target);
                Lights.SetPropertyBlock(block, LightSlot);
            }
        }
    }
}
