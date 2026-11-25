namespace SpBasic.Runtime
{
    public static partial class Qb
    {
        static string[] dataItems = new string[0];
        static bool[] dataQuoted = new bool[0];
        static int dataPos;

        /// <summary>Called once by generated code with every DATA item in program order.</summary>
        public static void DataInit(string[] items, bool[] quoted)
        {
            dataItems = items;
            dataQuoted = quoted;
            dataPos = 0;
        }

        public static void Restore(int index) => dataPos = index;

        public static string ReadStr()
        {
            if (dataPos >= dataItems.Length) throw new QbError(4);
            return dataItems[dataPos++];
        }

        public static double ReadNum()
        {
            if (dataPos >= dataItems.Length) throw new QbError(4);
            if (dataQuoted[dataPos]) throw new QbError(2);
            string s = dataItems[dataPos++];
            return Val(s);
        }
    }
}
