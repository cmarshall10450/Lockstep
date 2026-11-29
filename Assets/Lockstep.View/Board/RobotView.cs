using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// One robot on the board. Lives on the Robot prefab: the chassis renderer's material slots are
    /// paint (tinted per robot), dark, metal and visor (emissive, coloured by state).
    /// </summary>
    public sealed class RobotView : MonoBehaviour
    {
        public const int PaintSlot = 0;
        public const int VisorSlot = 3;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("Renderer with the paint/dark/metal/visor material slots.")]
        public Renderer Body;
        [Tooltip("Moves with the suspension bob; the cab, bed and antenna hang under it.")]
        public Transform Upper;
        [Tooltip("Where a carried crate sits, on the cargo bed.")]
        public Transform CarryPoint;

        MaterialPropertyBlock paintBlock;
        MaterialPropertyBlock visorBlock;
        Color paint;
        Color visor;
        Vector3 upperRest;
        float yaw;

        public Vector3 CarryPosition => CarryPoint != null ? CarryPoint.position : transform.position + Vector3.up * 0.3f;

        void Awake()
        {
            paintBlock = new MaterialPropertyBlock();
            visorBlock = new MaterialPropertyBlock();
            if (Upper != null) upperRest = Upper.localPosition;
        }

        public void SetPaint(Color color)
        {
            if (color == paint || Body == null) return;
            paint = color;
            paintBlock.SetColor(BaseColorId, color);
            Body.SetPropertyBlock(paintBlock, PaintSlot);
        }

        public void SetVisor(Color hdrColor)
        {
            if (hdrColor == visor || Body == null) return;
            visor = hdrColor;
            visorBlock.SetColor(EmissionColorId, hdrColor);
            visorBlock.SetColor(BaseColorId, hdrColor.maxColorComponent > 0.5f ? Color.black : new Color(0.05f, 0.05f, 0.06f));
            Body.SetPropertyBlock(visorBlock, VisorSlot);
        }

        /// <summary>
        /// Puts the robot at <paramref name="position"/> facing <paramref name="targetYaw"/> degrees.
        /// <paramref name="moving"/> is 0..1 through a move, which drives the suspension bob.
        /// <paramref name="snap"/> skips turning smoothly (used when scrubbing).
        /// </summary>
        public void Pose(Vector3 position, float targetYaw, float moving, bool snap, float deltaTime)
        {
            transform.position = position;
            yaw = snap ? targetYaw : Mathf.MoveTowardsAngle(yaw, targetYaw, 720f * deltaTime);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (Upper != null)
            {
                float bob = Mathf.Sin(moving * Mathf.PI) * 0.025f;
                Upper.localPosition = upperRest + new Vector3(0f, bob, 0f);
                Upper.localRotation = Quaternion.Euler(-Mathf.Sin(moving * Mathf.PI) * 4f, 0f, 0f);
            }
        }
    }
}
