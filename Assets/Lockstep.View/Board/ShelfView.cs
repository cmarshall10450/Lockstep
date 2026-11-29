using UnityEngine;

namespace Lockstep.View
{
    /// <summary>A storage rack: two decks, two crates per deck. Gives the spot for each slot.</summary>
    public sealed class ShelfView : MonoBehaviour
    {
        [Tooltip("Top of each deck, local Y.")]
        public float[] DeckHeights = { 0.05f, 0.42f };
        public float SlotSpacing = 0.4f;

        /// <summary>Where the crate in slot <paramref name="slot"/> (0 = front of the queue) sits.</summary>
        public Vector3 SlotPosition(int slot, int capacity)
        {
            // The top deck fills first, so the crates next in line are the ones you can see.
            int deck = Mathf.Max(0, DeckHeights.Length - 1 - slot / 2);
            bool alone = capacity == 1 || (capacity == 3 && slot == 2);
            float x = alone ? 0f : (slot % 2 == 0 ? -SlotSpacing / 2f : SlotSpacing / 2f);
            return transform.TransformPoint(new Vector3(x, DeckHeights[deck], 0f));
        }
    }
}
