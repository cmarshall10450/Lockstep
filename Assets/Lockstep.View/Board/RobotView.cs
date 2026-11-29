using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// One robot on the board, and its moving parts. Lives on the Robot prefab. The body and bed
    /// renderers' material slots are paint (tinted per robot), dark, metal and visor (emissive,
    /// coloured by state).
    /// <list type="bullet">
    /// <item>Treads scroll and road wheels roll with the distance driven. On a turn the two sides
    /// run in opposite directions.</item>
    /// <item>The cargo bed is a loading ramp: on GRAB and DROP its back end lowers to the floor on
    /// two hydraulic rams and comes back up.</item>
    /// <item>The roof beacon spins amber while the robot waits on a signal, lock or input.</item>
    /// <item>The antenna sways when the robot speeds up or slows down.</item>
    /// </list>
    /// All of it is worked out from the pose it is given, so scrubbing the timeline backwards runs
    /// the treads backwards too.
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

        [Header("Running gear")]
        public Renderer TreadLeft;
        public Renderer TreadRight;
        public Transform[] WheelsLeft = new Transform[0];
        public Transform[] WheelsRight = new Transform[0];
        public float WheelRadius = 0.05f;
        [Tooltip("Half the distance between the tracks, in model units.")]
        public float TrackHalfWidth = 0.235f;

        [Header("Loading ramp")]
        [Tooltip("The cargo bed, pivoting at its front edge. Same material slots as Body.")]
        public Transform Bed;
        public Renderer BedRenderer;
        public float BedTilt = 26f;
        [Tooltip("Unit-height rams, pivoting at their base, stretched to their anchors on the bed.")]
        public Transform[] Rams = new Transform[0];
        [Tooltip("Where each ram meets the bed, in the bed's space.")]
        public Vector3[] RamAnchors = new Vector3[0];

        [Header("Tools")]
        [Tooltip("Where held tools ride, on the cab's sides.")]
        public Transform[] ToolMounts = new Transform[0];

        [Header("Beacon and antenna")]
        public Transform BeaconLamp;
        public Renderer BeaconRenderer;
        [ColorUsage(false, true)] public Color BeaconOn = new Color(3.2f, 1.6f, 0.15f);
        public Transform Antenna;
        public Renderer AntennaRenderer;
        public int AntennaVisorSlot = 1;

        MaterialPropertyBlock paintBlock, visorBlock, beaconBlock;
        TextureScroller leftScroll, rightScroll;
        Color paint, visor, beacon = Color.clear;
        Vector3 upperRest;
        float yaw;
        bool posed;
        Vector3 lastPosition;
        float leftTravel, rightTravel;
        float speed, swing, swingVelocity, beaconSpin;

        public Vector3 CarryPosition => CarryPoint != null ? CarryPoint.position : transform.position + Vector3.up * 0.3f;
        public Quaternion CarryRotation => CarryPoint != null ? CarryPoint.rotation : transform.rotation;

        void Awake()
        {
            paintBlock = new MaterialPropertyBlock();
            visorBlock = new MaterialPropertyBlock();
            beaconBlock = new MaterialPropertyBlock();
            leftScroll.Init(TreadLeft);
            rightScroll.Init(TreadRight);
            if (Upper != null) upperRest = Upper.localPosition;
        }

        public void SetPaint(Color color)
        {
            if (color == paint || Body == null) return;
            paint = color;
            paintBlock.SetColor(BaseColorId, color);
            Body.SetPropertyBlock(paintBlock, PaintSlot);
            if (BedRenderer != null) BedRenderer.SetPropertyBlock(paintBlock, PaintSlot);
        }

        public void SetVisor(Color hdrColor)
        {
            if (hdrColor == visor || Body == null) return;
            visor = hdrColor;
            visorBlock.SetColor(EmissionColorId, hdrColor);
            visorBlock.SetColor(BaseColorId, hdrColor.maxColorComponent > 0.5f ? Color.black : new Color(0.05f, 0.05f, 0.06f));
            Body.SetPropertyBlock(visorBlock, VisorSlot);
            if (AntennaRenderer != null) AntennaRenderer.SetPropertyBlock(visorBlock, AntennaVisorSlot);
        }

        /// <summary>
        /// Puts the robot at <paramref name="position"/> facing <paramref name="targetYaw"/> degrees.
        /// <paramref name="moving"/> is 0..1 through a move, which drives the suspension bob, and
        /// <paramref name="lift"/> 0..1 through a GRAB or DROP, which drives the loading ramp.
        /// <paramref name="snap"/> skips smoothing (used when scrubbing).
        /// </summary>
        public void Pose(Vector3 position, float targetYaw, float moving, float lift, bool waiting, bool snap, float deltaTime)
        {
            float previousYaw = yaw;
            yaw = snap ? targetYaw : Mathf.MoveTowardsAngle(yaw, targetYaw, 720f * deltaTime);
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            DriveRunningGear(position, posed ? Mathf.DeltaAngle(previousYaw, yaw) : 0f, snap, deltaTime);
            lastPosition = position;
            posed = true;

            if (Upper != null)
            {
                float bob = Mathf.Sin(moving * Mathf.PI);
                Upper.localPosition = upperRest + new Vector3(0f, bob * 0.025f, 0f);
                Upper.localRotation = Quaternion.Euler(-bob * 4f, 0f, 0f);
            }

            // Lower fast, rise a little slower, like hydraulics taking the weight.
            float ramp = lift <= 0f ? 0f : lift < 0.4f ? Mathf.SmoothStep(0f, 1f, lift / 0.4f) : Mathf.SmoothStep(1f, 0f, (lift - 0.4f) / 0.6f);
            if (Bed != null) Bed.localRotation = Quaternion.Euler(-BedTilt * ramp, 0f, 0f);
            AimRams();

            Beacon(waiting, deltaTime);
        }

        void DriveRunningGear(Vector3 position, float turnDegrees, bool snap, float deltaTime)
        {
            float scale = Mathf.Max(0.01f, transform.lossyScale.x);
            Vector3 delta = posed ? position - lastPosition : Vector3.zero;
            if (delta.sqrMagnitude > 2.25f) delta = Vector3.zero; // a jump (new level, reset), not a drive
            float forward = Vector3.Dot(delta, transform.forward) / scale;
            float turn = turnDegrees * Mathf.Deg2Rad * TrackHalfWidth;
            // Turning clockwise (seen from above) drives the left track forward and the right back.
            leftTravel += forward + turn;
            rightTravel += forward - turn;

            // The tread on the ground stays put, so relative to the robot it runs backwards.
            leftScroll.SetV(TreadLeft, leftTravel);
            rightScroll.SetV(TreadRight, rightTravel);
            float r = Mathf.Max(0.005f, WheelRadius);
            Quaternion left = Quaternion.Euler(leftTravel / r * Mathf.Rad2Deg, 0f, 0f);
            Quaternion right = Quaternion.Euler(rightTravel / r * Mathf.Rad2Deg, 0f, 0f);
            foreach (Transform w in WheelsLeft) if (w != null) w.localRotation = left;
            foreach (Transform w in WheelsRight) if (w != null) w.localRotation = right;

            // Antenna: a damped spring pushed back by acceleration.
            if (Antenna == null) return;
            if (snap || deltaTime <= 0f)
            {
                speed = 0f;
                swing = swingVelocity = 0f;
            }
            else
            {
                float newSpeed = forward * scale / deltaTime;
                float accel = Mathf.Clamp((newSpeed - speed) / deltaTime, -60f, 60f);
                speed = newSpeed;
                swingVelocity += (-180f * swing - 9f * swingVelocity - accel * 3f) * deltaTime;
                swing = Mathf.Clamp(swing + swingVelocity * deltaTime, -25f, 25f);
            }
            Antenna.localRotation = Quaternion.Euler(swing, 0f, 0f);
        }

        void AimRams()
        {
            if (Bed == null) return;
            for (int i = 0; i < Rams.Length && i < RamAnchors.Length; i++)
            {
                Transform ram = Rams[i];
                if (ram == null || ram.parent == null) continue;
                Vector3 target = ram.parent.InverseTransformPoint(Bed.TransformPoint(RamAnchors[i]));
                Vector3 along = target - ram.localPosition;
                float length = along.magnitude;
                if (length < 0.001f) continue;
                ram.localRotation = Quaternion.FromToRotation(Vector3.up, along / length);
                ram.localScale = new Vector3(1f, length, 1f);
            }
        }

        void Beacon(bool waiting, float deltaTime)
        {
            if (BeaconLamp != null && waiting)
            {
                beaconSpin = Mathf.Repeat(beaconSpin + 540f * deltaTime, 360f);
                BeaconLamp.localRotation = Quaternion.Euler(0f, beaconSpin, 0f);
            }
            Color target = waiting ? BeaconOn : new Color(0.12f, 0.06f, 0.01f);
            if (BeaconRenderer == null || target == beacon) return;
            beacon = target;
            beaconBlock.SetColor(EmissionColorId, target);
            BeaconRenderer.SetPropertyBlock(beaconBlock);
        }
    }
}
