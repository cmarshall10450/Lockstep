using UnityEngine;

namespace Lockstep.View
{
    /// <summary>Turns a part about one of its local axes at a steady speed (degrees per second).</summary>
    public sealed class Spinner : MonoBehaviour
    {
        public Vector3 Axis = Vector3.up;
        public float DegreesPerSecond = 180f;

        void Update() => transform.Rotate(Axis, DegreesPerSecond * Time.deltaTime, Space.Self);
    }
}
