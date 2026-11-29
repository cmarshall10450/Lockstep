using UnityEngine;

namespace Lockstep.View
{
    /// <summary>Scrolls a texture by setting _BaseMap_ST (tiling and offset) through a property block.</summary>
    struct TextureScroller
    {
        static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

        MaterialPropertyBlock block;
        Vector2 tiling;
        float shown;

        public void Init(Renderer renderer)
        {
            block = new MaterialPropertyBlock();
            Material mat = renderer != null ? renderer.sharedMaterial : null;
            tiling = mat != null && mat.HasProperty("_BaseMap") ? mat.GetTextureScale("_BaseMap") : Vector2.one;
            shown = float.NaN;
        }

        /// <summary>Moves the texture <paramref name="v"/> world units along its V axis.</summary>
        public void SetV(Renderer renderer, float v)
        {
            if (renderer == null || block == null) return;
            float offset = Mathf.Repeat(v * tiling.y, 1f);
            if (offset == shown) return;
            shown = offset;
            block.SetVector(BaseMapStId, new Vector4(tiling.x, tiling.y, 0f, offset));
            renderer.SetPropertyBlock(block);
        }
    }
}
