using UnityEngine;

namespace Lockstep.View
{
    /// <summary>A tool rack: where its tool hangs while nobody holds it.</summary>
    public sealed class RackView : MonoBehaviour
    {
        public Transform Hook;

        public Vector3 HookPosition => Hook != null ? Hook.position : transform.position + Vector3.up * 0.5f;
        public Quaternion HookRotation => Hook != null ? Hook.rotation : transform.rotation;
    }
}
