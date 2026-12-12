using System;
using System.Text;

namespace AntepMuseum
{
    /// <summary>
    /// The names the voice contract gives a spoken line, in plain C# with no
    /// engine type, so the game and the offline proof compile this very file.
    ///
    /// id = eight lower-case hex digits of the 32-bit FNV-1a hash (offset 2166136261, prime 16777619,
    /// modulo 2^32) over the UTF-8 bytes of NFC(speaker) + "\n" + NFC(text), each trimmed of
    /// leading and trailing white space;
    /// slug = the speaker's folder under Resources/Voice.
    ///
    /// The speaker is the display name exactly as StoryScript holds it (TextHalil = "Halil Dede"), the
    /// text is the exact line handed to the speech box. The hash allocates nothing.
    /// </summary>
    public static class VoiceKey
    {
        private const uint Offset = 2166136261u, Prime = 16777619u;

        /// <summary>The eleven speaking people, as StoryScript names them.</summary>
        public static readonly string[] Speakers =
        {
            "Halil Dede", "Nermin Hanım", "Nuri Hoca", "Zeliha Hanım", "Bekir Usta", "Kâtip Sabri",
            "Terzi Hanife", "Gülsüm Ana", "Meryem Abla", "Yusuf Kalfa", "Arabacı Hasan"
        };

        /// <summary>Their folders under Resources/Voice, in the same order.</summary>
        public static readonly string[] Slugs =
        {
            "halil_dede", "nermin", "nuri_hoca", "zeliha", "bekir_usta", "katip_sabri",
            "terzi_hanife", "gulsum_ana", "meryem_abla", "yusuf_kalfa", "arabaci_hasan"
        };

        /// <summary>The contract's 32-bit hash of a line.</summary>
        public static uint Hash(string speaker, string text)
        {
            uint hash = Offset;
            hash = Feed(hash, Clean(speaker));
            hash = Byte(hash, '\n');
            return Feed(hash, Clean(text));
        }

        /// <summary>The contract's id of a line: eight lower-case hex digits.</summary>
        public static string Id(string speaker, string text) => Hash(speaker, text).ToString("x8");

        /// <summary>Reads an id as written in the manifest. Only eight lower-case hex digits are an id.</summary>
        public static bool TryParse(string id, out uint hash)
        {
            hash = 0;
            if (id == null || id.Length != 8) return false;
            for (int i = 0; i < 8; i++)
            {
                char c = id[i];
                int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (digit < 0) { hash = 0; return false; }
                hash = (hash << 4) | (uint)digit;
            }
            return true;
        }

        /// <summary>The slug of one of the eleven speakers, or null for anyone else (a date, a page, an empty plate).</summary>
        public static string Slug(string speaker)
        {
            string name = Clean(speaker);
            for (int i = 0; i < Speakers.Length; i++)
                if (string.Equals(Speakers[i], name, StringComparison.Ordinal)) return Slugs[i];
            return null;
        }

        /// <summary>
        /// Trimmed and in Unicode normal form C. Text typed in an editor is already composed, so a string
        /// made only of characters that NFC never changes (everything below U+0300, which holds the Turkish
        /// letters, and the quotes, dashes and ellipsis of U+2010 to U+205F) is returned as it is. Anything
        /// else goes through the runtime's normaliser; a runtime without one keeps the string unchanged.
        /// </summary>
        public static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            value = value.Trim();
            if (Composed(value)) return value;
            try { return value.Normalize(NormalizationForm.FormC); }
            catch (Exception) { return value; }
        }

        private static bool Composed(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c >= '̀' && (c < '‐' || c > ' ')) return false;
            }
            return true;
        }

        /// <summary>FNV-1a over the UTF-8 encoding of <paramref name="value"/>, written out by hand so nothing is allocated.</summary>
        private static uint Feed(uint hash, string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                int c = value[i];
                if (c < 0x80) { hash = Byte(hash, c); continue; }
                if (c < 0x800)
                {
                    hash = Byte(hash, 0xC0 | (c >> 6));
                    hash = Byte(hash, 0x80 | (c & 0x3F));
                    continue;
                }
                if (char.IsHighSurrogate((char)c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    int point = char.ConvertToUtf32((char)c, value[++i]);
                    hash = Byte(hash, 0xF0 | (point >> 18));
                    hash = Byte(hash, 0x80 | ((point >> 12) & 0x3F));
                    hash = Byte(hash, 0x80 | ((point >> 6) & 0x3F));
                    hash = Byte(hash, 0x80 | (point & 0x3F));
                    continue;
                }
                // A lone surrogate half is written as U+FFFD, as Encoding.UTF8 writes it.
                if (char.IsSurrogate((char)c)) c = 0xFFFD;
                hash = Byte(hash, 0xE0 | (c >> 12));
                hash = Byte(hash, 0x80 | ((c >> 6) & 0x3F));
                hash = Byte(hash, 0x80 | (c & 0x3F));
            }
            return hash;
        }

        private static uint Byte(uint hash, int value) => unchecked((hash ^ (uint)(value & 0xFF)) * Prime);
    }
}
