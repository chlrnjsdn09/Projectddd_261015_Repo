using System;
using UnityEngine;

namespace ABS
{
    [Serializable]
    public class PixelationProperty : PropertyBase
    {
        public const int MIN_SCALE = 2;
        public const int MAX_SCALE = 8;

        public bool on = false;
        public int scale = 4;

        public int GetActiveScale()
        {
            return on ? Mathf.Clamp(scale, MIN_SCALE, MAX_SCALE) : 1;
        }
    }
}
