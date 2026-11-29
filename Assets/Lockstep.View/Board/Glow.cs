using UnityEngine;

namespace Lockstep.View
{
    /// <summary>Sets one renderer slot's emission through a property block, only when it changes.</summary>
    struct Glow
    {
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        MaterialPropertyBlock block;
        Color shown;

        public void Set(Renderer renderer, int slot, Color hdr)
        {
            if (renderer == null) return;
            if (block == null)
            {
                block = new MaterialPropertyBlock();
                shown = new Color(-1f, -1f, -1f);
            }
            if (hdr == shown) return;
            shown = hdr;
            block.SetColor(EmissionColorId, hdr);
            renderer.SetPropertyBlock(block, slot);
        }
    }
}
