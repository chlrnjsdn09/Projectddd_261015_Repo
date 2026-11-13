using System;

namespace ABS
{
    public enum PackingMethod
    {
        Optimized,
        InOrder,
        ByColumn,
        ByRow
    }

    [Serializable]
    public class PackingProperty : PropertyBase
    {
        public bool on = true;
        public PackingMethod method = PackingMethod.Optimized;
        public int maxAtlasSizeIndex = 5;
        public int minAtlasSizeIndex = 1;
        public int padding = 0;
        public int columnCount = 4;
        public int rowCount = 4;
    }
}
