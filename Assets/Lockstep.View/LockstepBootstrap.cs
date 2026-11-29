using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Makes Play work in any scene: if the open scene has no <see cref="LockstepGame"/>, this
    /// spawns the LockstepGame prefab (UI, sun, post-processing) from Resources.
    /// Assets/Scenes/Main.unity already contains it.
    /// </summary>
    static class LockstepBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Spawn()
        {
            if (Object.FindFirstObjectByType<LockstepGame>() != null) return;
            var prefab = Resources.Load<GameObject>("LockstepGame");
            if (prefab == null)
            {
                Debug.LogError("Lockstep: Resources/LockstepGame.prefab is missing. Run Lockstep ▸ Rebuild Art in the editor.");
                return;
            }
            Object.Instantiate(prefab).name = "LockstepGame";
        }
    }
}
