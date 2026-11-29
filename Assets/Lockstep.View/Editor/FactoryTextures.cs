using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lockstep.View.Editor
{
    /// <summary>A painted texture and the normal map made from its height.</summary>
    struct Surface
    {
        public Texture2D Albedo;
        public Texture2D Normal;
    }

    /// <summary>
    /// Paints Lockstep's world textures procedurally and saves them as PNGs under
    /// Assets/Art/Textures. Each one is seamless and deterministic, and each comes with a normal
    /// map derived from a height field, so seams, rivets, grain and treads catch the light
    /// instead of being flat colour. Tintable surfaces (robot paint, crate wood, barrels) are
    /// painted light and neutral so the material colour shows through.
    /// </summary>
    static class FactoryTextures
    {
        const string Dir = "Assets/Art/Textures";

        // ------------------------------------------------------------ board

        /// <summary>Diamond tread plate for one floor tile: bevelled edges and a rivet in each corner.</summary>
        public static Surface TreadPlate() => Make("TreadPlate", 256, 3f, (u, v) =>
        {
            float g = 0.55f + (Noise(u, v, 8, 1) - 0.5f) * 0.08f + (Noise(u, v, 32, 2) - 0.5f) * 0.04f;
            float h = 0.5f;

            const int cells = 6;
            float cu = u * cells, cv = v * cells;
            int ix = Mathf.FloorToInt(cu), iy = Mathf.FloorToInt(cv);
            float fx = cu - ix - 0.5f, fy = cv - iy - 0.5f;
            float s = ((ix + iy) & 1) == 0 ? 1f : -1f;
            float along = (fx + s * fy) * 0.7071f, across = (fx - s * fy) * 0.7071f;
            float bar = Mathf.Clamp01(1f - Mathf.Abs(across) / 0.08f) * Mathf.Clamp01((0.3f - Mathf.Abs(along)) / 0.05f);
            g += bar * 0.08f;
            h += bar * 0.35f;

            float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 256f;
            float bevel = Mathf.Clamp01((edge - 2f) / 6f);
            h *= bevel;
            g = Mathf.Lerp(0.25f, g, Mathf.Clamp01(edge / 3f));

            foreach (Vector2 c in new[] { new Vector2(0.075f, 0.075f), new Vector2(0.925f, 0.075f), new Vector2(0.075f, 0.925f), new Vector2(0.925f, 0.925f) })
            {
                float d = Vector2.Distance(new Vector2(u, v), c);
                if (d < 0.024f)
                {
                    float dome = Mathf.Sqrt(1f - (d / 0.024f) * (d / 0.024f));
                    h = Mathf.Max(h, 0.5f + dome * 0.5f);
                    g = 0.6f + dome * 0.15f;
                }
            }
            // Scuffs where robots drive.
            float wear = Noise(u, v, 4, 3);
            g += Mathf.Clamp01((wear - 0.6f) * 3f) * 0.05f;
            return (new Color(g * 0.96f, g * 0.98f, g), h);
        });

        /// <summary>Painted steel wall panel: a seam at the tile edge, a rib near the top, grime low down.</summary>
        public static Surface WallPanel() => Make("WallPanel", 256, 2.5f, (u, v) =>
        {
            var c = new Color(0.22f, 0.27f, 0.3f);
            float n = (Noise(u, v, 16, 3) - 0.5f) * 0.06f + (Noise(u, v, 64, 4) - 0.5f) * 0.035f;
            c += new Color(n, n * 1.05f, n * 1.1f);
            float h = 0.5f;

            float px = Mathf.Min(u, 1f - u) * 256f;
            if (px < 3f) { c *= 0.35f; h = 0.1f; }
            else if (px < 6f) { h = 0.1f + (px - 3f) / 3f * 0.4f; }

            if (v > 0.56f && v < 0.66f)
            {
                float rib = Mathf.Sin((v - 0.56f) / 0.1f * Mathf.PI);
                h += rib * 0.3f;
                c *= 1f + rib * 0.12f;
            }

            for (int i = 0; i < 4; i++)
            {
                float d = Mathf.Min(Vector2.Distance(new Vector2(u, v), new Vector2(0.05f, 0.12f + i * 0.25f)),
                                    Vector2.Distance(new Vector2(u, v), new Vector2(0.95f, 0.12f + i * 0.25f)));
                if (d < 0.018f)
                {
                    float dome = Mathf.Sqrt(1f - (d / 0.018f) * (d / 0.018f));
                    h = Mathf.Max(h, 0.5f + dome * 0.5f);
                    c = Color.Lerp(c, new Color(0.45f, 0.48f, 0.5f), dome * 0.7f);
                }
            }

            float grime = Mathf.Clamp01((0.34f - v) * 3f) * (0.6f + Noise(u, v, 8, 5) * 0.8f);
            c = Color.Lerp(c, new Color(0.07f, 0.065f, 0.06f), grime * 0.55f);
            // Streaks running down from the rib.
            float streak = Noise(u, v / 12f, 48, 15);
            if (v < 0.56f) c *= 1f - Mathf.Clamp01((streak - 0.55f) * 2f) * 0.18f;
            if (Noise(u, v, 128, 6) > 0.8f && Noise(u, v, 16, 7) > 0.55f) c = Color.Lerp(c, new Color(0.52f, 0.54f, 0.56f), 0.45f);
            return (c, h);
        });

        /// <summary>Diagonal yellow and black hazard stripes, worn at the edges.</summary>
        public static Surface Hazard() => Make("Hazard", 128, 1.5f, (u, v) =>
        {
            float t = (u + v) * 4f;
            float f = t - Mathf.Floor(t);
            bool yellow = f < 0.5f;
            Color c = yellow ? new Color(0.94f, 0.71f, 0.09f) : new Color(0.075f, 0.075f, 0.08f);
            float n = (Noise(u, v, 16, 20) - 0.5f) * 0.08f;
            c += new Color(n, n, n * 0.5f);
            float wear = Noise(u, v, 32, 8) * 0.6f + Noise(u, v, 128, 9) * 0.4f;
            float h = 0.6f;
            if (wear > 0.66f)
            {
                c = Color.Lerp(c, new Color(0.34f, 0.32f, 0.29f), (wear - 0.66f) * 2.6f);
                h = 0.4f; // chipped paint sits lower
            }
            return (c, h);
        });

        /// <summary>Factory floor concrete, one texture per 4x4 metres, with expansion joints at its edges.</summary>
        public static Surface Concrete() => Make("Concrete", 512, 1.2f, (u, v) =>
        {
            float g = 0.23f + (Noise(u, v, 6, 10) - 0.5f) * 0.025f + (Noise(u, v, 24, 11) - 0.5f) * 0.03f + (Noise(u, v, 96, 12) - 0.5f) * 0.045f
                      + (Noise(u, v, 256, 14) - 0.5f) * 0.03f;
            g -= Mathf.Clamp01((0.32f - Noise(u, v, 4, 13)) * 4f) * 0.02f;
            float h = 0.5f + (Noise(u, v, 96, 12) - 0.5f) * 0.3f + (Noise(u, v, 256, 14) - 0.5f) * 0.2f;
            float px = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 512f;
            if (px < 2f) { g = 0.1f; h = 0f; }
            return (new Color(g, g * 0.985f, g * 0.96f), h);
        });

        // ------------------------------------------------------------ robots, crates and props

        /// <summary>
        /// Light painted steel for tinting: panel seams every half texture, rivets along them,
        /// chipped edges and a little grime. Robot bodies, barrels and columns use it.
        /// </summary>
        public static Surface PaintedMetal() => Make("PaintedMetal", 256, 1.1f, (u, v) =>
        {
            float g = 0.86f + (Noise(u, v, 8, 30) - 0.5f) * 0.06f + (Noise(u, v, 64, 31) - 0.5f) * 0.04f;
            float h = 0.6f;
            float su = (u * 2f) % 1f, sv = (v * 2f) % 1f;
            float seam = Mathf.Min(Mathf.Min(su, 1f - su), Mathf.Min(sv, 1f - sv)) * 128f;
            if (seam < 1.5f) { g *= 0.45f; h = 0.15f; }
            else if (seam < 4f) h = 0.15f + (seam - 1.5f) / 2.5f * 0.45f;
            // Rivets beside the seams.
            for (int i = 0; i < 4; i++)
            for (int j = 0; j < 2; j++)
            {
                var c = new Vector2(j * 0.5f + 0.06f, i * 0.25f + 0.125f);
                float d = Vector2.Distance(new Vector2(u, v), c);
                if (d < 0.016f)
                {
                    float dome = Mathf.Sqrt(1f - (d / 0.016f) * (d / 0.016f));
                    h = Mathf.Max(h, 0.6f + dome * 0.4f);
                    g *= 0.92f + dome * 0.1f;
                }
            }
            // Chipped paint shows dark steel; grime gathers in patches.
            float chip = Noise(u, v, 24, 32) * 0.65f + Noise(u, v, 8, 33) * 0.35f;
            Color col = new Color(g, g, g * 0.98f);
            if (chip > 0.8f)
            {
                col = Color.Lerp(col, new Color(0.3f, 0.31f, 0.33f), Mathf.Clamp01((chip - 0.8f) * 8f));
                h -= 0.15f;
            }
            float grime = Mathf.Clamp01((Noise(u, v, 4, 34) - 0.6f) * 3f) * 0.12f;
            col *= 1f - grime;
            return (col, h);
        });

        /// <summary>Rubber track: ridges across the tread with a worn centre.</summary>
        public static Surface Rubber() => Make("Rubber", 128, 0.9f, (u, v) =>
        {
            float ridge = Mathf.Abs(Mathf.Sin(v * Mathf.PI * 8f));
            float h = Mathf.Pow(ridge, 0.6f);
            float g = 0.09f + h * 0.05f + (Noise(u, v, 32, 40) - 0.5f) * 0.03f;
            g += Mathf.Clamp01(1f - Mathf.Abs(u - 0.5f) * 4f) * 0.02f;
            return (new Color(g, g, g * 1.05f), h);
        });

        /// <summary>Brushed steel: fine streaks along the texture's width.</summary>
        public static Surface BrushedMetal() => Make("BrushedMetal", 256, 0.35f, (u, v) =>
        {
            float streak = Noise(u, v / 32f, 256, 50) * 0.6f + Noise(u, v / 16f, 128, 51) * 0.4f;
            float g = 0.62f + (streak - 0.5f) * 0.14f + (Noise(u, v, 8, 52) - 0.5f) * 0.05f;
            float h = 0.5f + (streak - 0.5f) * 0.3f;
            return (new Color(g * 0.98f, g, g * 1.02f), h);
        });

        /// <summary>Crate planks, painted light so the crate's value colour tints them: grain, gaps, nails.</summary>
        public static Surface WoodPlanks() => Make("WoodPlanks", 256, 1.6f, (u, v) =>
        {
            const int planks = 3;
            float pu = u * planks;
            int plank = Mathf.FloorToInt(pu);
            float fu = pu - plank;
            // Grain runs along the plank (v), wobbling a little.
            float grain = Noise(fu * 0.3f + plank * 0.37f, v * 1f, 64, 60 + plank);
            float rings = Mathf.Sin((v * 9f + grain * 3f + plank) * Mathf.PI) * 0.5f + 0.5f;
            float g = 0.78f + (rings - 0.5f) * 0.12f + (Noise(u, v, 128, 61) - 0.5f) * 0.06f;
            float h = 0.55f + (rings - 0.5f) * 0.15f;
            float gap = Mathf.Min(fu, 1f - fu) * 256f / planks;
            if (gap < 1.5f) { g *= 0.35f; h = 0f; }
            else if (gap < 3.5f) h *= (gap - 1.5f) / 2f;
            // Nail heads near each plank's ends.
            foreach (float nv in new[] { 0.08f, 0.92f })
            {
                float d = Vector2.Distance(new Vector2(fu, v * planks), new Vector2(0.5f, nv * planks)) / planks;
                if (d < 0.012f) { g = 0.35f; h = 0.8f; }
            }
            return (new Color(g, g * 0.97f, g * 0.92f), h);
        });

        /// <summary>Cardboard: faint corrugation and creases.</summary>
        public static Surface Cardboard() => Make("Cardboard", 128, 0.8f, (u, v) =>
        {
            float corr = Mathf.Sin(u * Mathf.PI * 24f) * 0.5f + 0.5f;
            float g = 0.62f + (corr - 0.5f) * 0.04f + (Noise(u, v, 16, 70) - 0.5f) * 0.08f;
            float h = 0.5f + (corr - 0.5f) * 0.12f;
            float crease = Mathf.Abs(v - 0.5f) * 128f;
            if (crease < 1.5f) { g *= 0.85f; h = 0.3f; }
            return (new Color(g, g * 0.77f, g * 0.5f), h);
        });

        // ------------------------------------------------------------ plumbing

        static Surface Make(string name, int size, float bumpStrength, Func<float, float, (Color color, float height)> shade)
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/Art", "Textures");
            var colors = new Color[size * size];
            var heights = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var (c, h) = shade((x + 0.5f) / size, (y + 0.5f) / size);
                    c.a = 1f;
                    colors[y * size + x] = c;
                    heights[y * size + x] = h;
                }

            // Normals from the height field by central differences, wrapping at the edges so the
            // normal map tiles as seamlessly as the colour does.
            var normals = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float hl = heights[y * size + (x + size - 1) % size], hr = heights[y * size + (x + 1) % size];
                    float hd = heights[((y + size - 1) % size) * size + x], hu = heights[((y + 1) % size) * size + x];
                    var n = new Vector3((hl - hr) * bumpStrength, (hd - hu) * bumpStrength, 1f).normalized;
                    normals[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }

            return new Surface
            {
                Albedo = Save(name, size, colors, false),
                Normal = Save(name + "_Normal", size, normals, true),
            };
        }

        static Texture2D Save(string name, int size, Color[] pixels, bool normalMap)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, normalMap);
            tex.SetPixels(pixels);
            tex.Apply();
            string path = Dir + "/" + name + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normalMap;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Seamless value noise in 0..1 with <paramref name="period"/> cells across the texture.</summary>
        // Seamless only when u and v each span whole periods: keep any scale on u or v such that
        // scale * period is a whole number.
        static float Noise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float tx = x - x0, ty = y - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);
            float a = Hash(x0, y0, period, seed), b = Hash(x0 + 1, y0, period, seed);
            float c = Hash(x0, y0 + 1, period, seed), d = Hash(x0 + 1, y0 + 1, period, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        static float Hash(int x, int y, int period, int seed)
        {
            x = ((x % period) + period) % period;
            y = ((y % period) + period) % period;
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }
    }
}
