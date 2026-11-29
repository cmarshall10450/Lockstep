using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lockstep.View.Editor
{
    /// <summary>
    /// Paints the factory textures procedurally (seamless, deterministic) and saves them as PNGs
    /// under Assets/Art/Textures: steel tread plate, painted wall panels, hazard stripes, concrete.
    /// </summary>
    static class FactoryTextures
    {
        const string Dir = "Assets/Art/Textures";

        /// <summary>Diamond tread plate for one floor tile: bevelled edges and a rivet in each corner.</summary>
        public static Texture2D TreadPlate() => Save("TreadPlate", 256, (u, v) =>
        {
            float g = 0.55f + (Noise(u, v, 8, 1) - 0.5f) * 0.07f + (Noise(u, v, 32, 2) - 0.5f) * 0.035f;

            // Raised diamond bars, alternating direction cell to cell.
            const int cells = 6;
            float cu = u * cells, cv = v * cells;
            int ix = Mathf.FloorToInt(cu), iy = Mathf.FloorToInt(cv);
            float fx = cu - ix - 0.5f, fy = cv - iy - 0.5f;
            float s = ((ix + iy) & 1) == 0 ? 1f : -1f;
            float along = (fx + s * fy) * 0.7071f, across = (fx - s * fy) * 0.7071f;
            if (Mathf.Abs(across) < 0.075f && Mathf.Abs(along) < 0.3f) g += 0.1f - across * 0.9f;

            // Gap and bevel at the plate's edges.
            float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 256f;
            if (edge < 2.5f) g = 0.22f;
            else if (edge < 7f)
            {
                // Lit from the top-left: the left and top bevels catch the light.
                float nearest = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                g += nearest == u || nearest == 1f - v ? 0.09f : -0.09f;
            }

            // Corner rivets.
            foreach (Vector2 c in new[] { new Vector2(0.075f, 0.075f), new Vector2(0.925f, 0.075f), new Vector2(0.075f, 0.925f), new Vector2(0.925f, 0.925f) })
            {
                float d = Vector2.Distance(new Vector2(u, v), c);
                if (d < 0.021f) g = 0.74f - d * 9f;
                else if (d < 0.028f) g = 0.3f;
            }
            return new Color(g * 0.96f, g * 0.98f, g, 1f);
        });

        /// <summary>Painted steel wall panel: a seam at the tile edge, a rib near the top, grime low down.</summary>
        public static Texture2D WallPanel() => Save("WallPanel", 256, (u, v) =>
        {
            var c = new Color(0.20f, 0.24f, 0.27f);
            float n = (Noise(u, v, 16, 3) - 0.5f) * 0.05f + (Noise(u, v, 64, 4) - 0.5f) * 0.03f;
            c += new Color(n, n, n);

            float px = Mathf.Min(u, 1f - u) * 256f;
            if (px < 2.5f) c = new Color(0.05f, 0.06f, 0.07f);
            else if (px < 5f) c += new Color(0.07f, 0.07f, 0.07f);

            if (v > 0.58f && v < 0.6f) c += new Color(0.09f, 0.09f, 0.09f);
            else if (v >= 0.6f && v < 0.64f) c -= new Color(0.05f, 0.05f, 0.05f);

            for (int i = 0; i < 4; i++)
            {
                float d = Mathf.Min(Vector2.Distance(new Vector2(u, v), new Vector2(0.045f, 0.12f + i * 0.25f)),
                                    Vector2.Distance(new Vector2(u, v), new Vector2(0.955f, 0.12f + i * 0.25f)));
                if (d < 0.016f) c = new Color(0.42f, 0.45f, 0.48f) * (1f - d * 20f);
            }

            // Grime rising from the floor, and scuffs showing bare metal.
            float grime = Mathf.Clamp01((0.32f - v) * 3f) * (0.6f + Noise(u, v, 8, 5) * 0.8f);
            c = Color.Lerp(c, new Color(0.07f, 0.065f, 0.06f), grime * 0.55f);
            if (Noise(u, v, 128, 6) > 0.8f && Noise(u, v, 16, 7) > 0.55f) c = Color.Lerp(c, new Color(0.5f, 0.52f, 0.54f), 0.5f);
            c.a = 1f;
            return c;
        });

        /// <summary>Diagonal yellow and black hazard stripes, slightly worn.</summary>
        public static Texture2D Hazard() => Save("Hazard", 128, (u, v) =>
        {
            float t = (u + v) * 4f;
            bool yellow = t - Mathf.Floor(t) < 0.5f;
            Color c = yellow ? new Color(0.93f, 0.70f, 0.08f) : new Color(0.07f, 0.07f, 0.075f);
            float wear = Noise(u, v, 32, 8) * 0.6f + Noise(u, v, 128, 9) * 0.4f;
            if (wear > 0.68f) c = Color.Lerp(c, new Color(0.32f, 0.3f, 0.27f), (wear - 0.68f) * 2.5f);
            c.a = 1f;
            return c;
        });

        /// <summary>Factory floor concrete, one texture per 4x4 metres, with expansion joints at its edges.</summary>
        public static Texture2D Concrete() => Save("Concrete", 512, (u, v) =>
        {
            // Mostly fine grain; the broad variation is kept faint so it doesn't read as camouflage.
            float g = 0.23f + (Noise(u, v, 6, 10) - 0.5f) * 0.025f + (Noise(u, v, 24, 11) - 0.5f) * 0.03f + (Noise(u, v, 96, 12) - 0.5f) * 0.045f
                      + (Noise(u, v, 256, 14) - 0.5f) * 0.03f;
            g -= Mathf.Clamp01((0.32f - Noise(u, v, 4, 13)) * 4f) * 0.02f;
            float px = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 512f;
            if (px < 1.5f) g = 0.1f;
            return new Color(g, g * 0.985f, g * 0.96f, 1f);
        });

        static Texture2D Save(string name, int size, Func<float, float, Color> shade)
        {
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/Art", "Textures");
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = shade((x + 0.5f) / size, (y + 0.5f) / size);
            tex.SetPixels(pixels);
            tex.Apply();
            string path = Dir + "/" + name + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Seamless value noise in 0..1 with <paramref name="period"/> cells across the texture.</summary>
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
