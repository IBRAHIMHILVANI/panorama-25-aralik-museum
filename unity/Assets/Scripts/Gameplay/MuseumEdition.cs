using System;

namespace AntepMuseum
{
    /// <summary>
    /// Runtime edition selector. When TourOnly is active (standalone museum visit build),
    /// the title screen offers free-roam and guided tour modes without story progression:
    /// tour and nothing of the story, the saved story is not read, and of the story's people only the
    /// museum attendant stands in the halls. The halls, the walk, the museum cards and the visitors of
    /// today are the same as in the whole game.
    ///
    /// Built in with the scripting define ANTEP_TOUR (Tools/build_campaign.sh tour); any player also
    /// becomes this edition for one run with the argument -antep-tour, which is how it is tested.
    /// </summary>
    public static class MuseumEdition
    {
        public static readonly bool TourOnly =
#if ANTEP_TOUR
            true;
#else
            Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-tour") >= 0;
#endif
    }
}
