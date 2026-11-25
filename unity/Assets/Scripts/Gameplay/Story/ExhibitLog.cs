using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Tracks which museum exhibit cards the visitor has opened on this device.
    /// Stored as a compact bitmask in PlayerPrefs across tour sessions.
    /// </summary>
    public sealed class ExhibitLog
    {
        public const int Total = 27;
        private const string Setting = "antep-cards";
        private int opened;

        public ExhibitLog() => opened = PlayerPrefs.GetInt(Setting, 0) & ((1 << Total) - 1);

        public int Count
        {
            get
            {
                int count = 0;
                for (int bits = opened; bits != 0; bits &= bits - 1) count++;
                return count;
            }
        }

        public bool Has(int number) => number >= 0 && number < Total && (opened & 1 << number) != 0;

        /// <summary>Records an exhibit card. Returns true the first time it is opened.</summary>
        public bool Mark(int number, bool keep)
        {
            if (number < 0 || number >= Total || Has(number)) return false;
            opened |= 1 << number;
            if (keep)
            {
                PlayerPrefs.SetInt(Setting, opened);
                PlayerPrefs.Save();
            }
            return true;
        }
    }
}
