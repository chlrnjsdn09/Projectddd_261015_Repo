namespace ABS
{
    public class Frame : System.IEquatable<Frame>
    {
        public static Frame BEGIN = new Frame(0, 0);

        public int index;
        public float time;

        public Frame(int index, float time)
        {
            this.index = index;
            this.time = time;
        }

        public bool Equals(Frame other)
        {
            if (ReferenceEquals(other, null))
                return false;

            return index == other.index;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as Frame);
        }

        public override int GetHashCode()
        {
            return index;
        }
    }
}
