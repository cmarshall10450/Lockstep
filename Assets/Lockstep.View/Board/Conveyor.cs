using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// The input conveyor: the belt runs and the rollers turn until a crate is waiting to be picked
    /// up, then they stop; the gantry lamp glows brighter while a crate is ready.
    /// </summary>
    public sealed class Conveyor : MonoBehaviour
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public Renderer Belt;
        public Transform[] Rollers = new Transform[0];
        public float RollerRadius = 0.036f;
        [Tooltip("Belt speed in world units per second while running.")]
        public float Speed = 0.6f;
        public Renderer Lamp;
        public int LampSlot;
        [ColorUsage(false, true)] public Color LampReady = new Color(0.5f, 3.2f, 1.1f);
        [ColorUsage(false, true)] public Color LampIdle = new Color(0.1f, 0.5f, 0.2f);

        TextureScroller scroller;
        MaterialPropertyBlock lampBlock;
        float travelled, speed;
        bool ready;
        Color lamp;

        void Awake()
        {
            scroller.Init(Belt);
            lampBlock = new MaterialPropertyBlock();
        }

        /// <summary><paramref name="crateReady"/>: a crate sits at the end of the belt.</summary>
        public void SetReady(bool crateReady) => ready = crateReady;

        void Update()
        {
            float dt = Time.deltaTime;
            // The belt spins up and down rather than starting and stopping dead.
            speed = Mathf.MoveTowards(speed, ready ? 0f : Speed, Speed * 4f * dt);
            travelled += speed * dt;
            // The belt's top runs towards -Z, away from the gantry; its V runs the other way there.
            scroller.SetV(Belt, -travelled);
            float angle = -travelled / RollerRadius * Mathf.Rad2Deg;
            foreach (Transform roller in Rollers)
                if (roller != null) roller.localRotation = Quaternion.Euler(angle, 0f, 0f);

            Color target = ready ? LampReady * (0.85f + 0.15f * Mathf.Sin(Time.time * 5f)) : LampIdle;
            if (Lamp != null && target != lamp)
            {
                lamp = target;
                lampBlock.SetColor(EmissionColorId, target);
                Lamp.SetPropertyBlock(lampBlock, LampSlot);
            }
        }
    }
}
