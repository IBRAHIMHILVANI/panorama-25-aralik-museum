using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Which museum cards the visitor has opened. It belongs to the device, not to one story
    /// save, so a new story or a free tour keeps the collection. One bit per exhibit number.
    /// SEAM: public so that the editor check can compare the generated sites with Total. Total is
    /// frozen : it becomes Quest.CardCount in the same merge that adds the three new card
    /// sites, because the check, the card log and the Sites table must change together.
    /// </summary>
    public sealed class ExhibitLog
    {
        public const int Total = Quest.CardCount;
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

        /// <summary>Records a card. Returns true the first time. <paramref name="keep"/> false leaves the device record untouched.</summary>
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
