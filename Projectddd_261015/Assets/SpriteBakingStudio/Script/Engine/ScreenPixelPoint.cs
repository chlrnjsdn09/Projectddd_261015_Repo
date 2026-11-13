using UnityEngine;

namespace ABS
{
    public struct ScreenPixelPoint
    {
        public int x;
        public int y;

        public ScreenPixelPoint(int x, int y)
        {
            this.x = x;
            this.y = y;
        }

        public ScreenPixelPoint(Vector3 screenPosition)
        {
            x = (int)screenPosition.x;
            y = (int)screenPosition.y;

            if (x < 0)
                x = 0;
            if (y < 0)
                y = 0;
        }
    }
}
