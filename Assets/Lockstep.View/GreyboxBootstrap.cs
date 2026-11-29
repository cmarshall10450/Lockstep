using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Starts the greybox game in whatever scene is open when you press Play, so there's no
    /// scene to set up. Remove this once the game has a real scene with a GreyboxGame in it.
    /// </summary>
    static class GreyboxBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Spawn()
        {
            if (Object.FindFirstObjectByType<GreyboxGame>() != null) return;
            new GameObject("Lockstep Greybox").AddComponent<GreyboxGame>();
        }
    }
}
