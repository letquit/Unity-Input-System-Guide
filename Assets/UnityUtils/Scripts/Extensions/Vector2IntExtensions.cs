using UnityEngine;

namespace UnityUtils
{
    public static class Vector2IntExtensions
    {
        /// <summary>
        /// Returns a random integer between x (inclusive) and y (inclusive).
        /// Useful with MinMaxRange attributes where Vector2Int stores (min, max).
        /// </summary>
        /// <param name="range">The range where x is min and y is max.</param>
        /// <returns>A random integer between range.x and range.y, both inclusive.</returns>
        public static int Random(this Vector2Int range)
        {
            return UnityEngine.Random.Range(range.x, range.y + 1);
        }
    }
}
