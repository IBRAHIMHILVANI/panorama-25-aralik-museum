using UnityEngine;

namespace AntepMuseum
{
    /// <summary>Named sound moments. Callers never touch clips or sources.</summary>
    public enum Cue { Tap, Confirm, Deny, Open, Close, Page, Pickup, Solve, Fail, Chapter, Warning, WaveStart, WaveWon, Doors, Bell, Arrive }

    /// <summary>
    /// The game's single sound entry point. Every call is safe before the audio
    /// rig exists and with sound muted, so gameplay code never checks for it.
    /// The rig builds itself the first time it is needed; no scene contains it.
    /// </summary>
    public static class MuseumSound
    {
        /// <summary>One-shot interface or story sound.</summary>
        public static void Play(Cue cue, float volume = 1f)
        {
            var rig = SoundRig.Instance;
            if (rig) rig.Play(cue, volume);
        }

        /// <summary>One footfall. surface: 0 stone, 1 carpet, 2 wood, 3 tram floor, 4 pavement. speed01: 0 slow walk … 1 full run.</summary>
        public static void Footstep(int surface, float speed01)
        {
            var rig = SoundRig.Instance;
            if (rig) rig.Footstep(surface, speed01);
        }

        /// <summary>
        /// Cross-fades room tone and music mood for a hall (0 station … 8 cinema). A negative number is the
        /// title screen: the tone behind the menu stays and the music comes forward. Any call ends a battle bed.
        /// </summary>
        public static void EnterRoom(int room)
        {
            var rig = SoundRig.Instance;
            if (rig) rig.EnterRoom(room);
        }

        /// <summary>True while a panel covers the world: the world bed ducks and softens.</summary>
        public static void Menu(bool open)
        {
            var rig = SoundRig.Instance;
            if (rig) rig.Menu(open);
        }

        /// <summary>Panorama finale bed. battle=false returns to the hall tone. intensity01 follows the wave pressure.</summary>
        public static void Panorama(bool battle, float intensity01)
        {
            var rig = SoundRig.Instance;
            if (rig) rig.Panorama(battle, intensity01);
        }

        /// <summary>Phone haptic tick. 0 light, 1 medium, 2 heavy. No effect on desktop.</summary>
        public static void Haptic(int strength) => MuseumHaptics.Pulse(strength);
    }
}
