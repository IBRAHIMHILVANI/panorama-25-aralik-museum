using System;
using System.Collections;
using UnityEngine;

namespace AntepMuseum
{
    // How the five gates of Quest.Gates reach the scene.
    //
    // Whether a gate is open is story.gates and nothing else (rule K10). A MuseumGate lives in a hall
    // scene and is rebuilt shut every time its hall loads, so nothing here trusts the objects: they are
    // told again after every hall load, before every placement of the visitor (the core calls
    // GatesApply there), and whenever the Journey's gates differ from what was last told (GatesTick).
    public sealed partial class MuseumGame
    {
        private const int GatesAll = (1 << Quest.GateCount) - 1;
        private const int GatesFree = -1;               // gatesShown: nothing holds the gates (tour, old story, no story), every rope is down
        private const int GatesUntold = -2;             // gatesShown: no gate has been told anything yet
        private const float GatesReach = 3f;            // a gate opens when the visitor's feet are this close to its opening, flat
        private const float GatesStorey = 1.5f;         // and no farther than this above or below its floor
        private const float GatesGlanceSeconds = 1.6f;  // GateGlance: how long the camera looks
        private const float GatesGlanceLead = .45f;     // GateGlance: how long the rope is seen standing before it falls
        private const float GatesLoadPatience = 8f;     // GateGlance: longest wait for the gate's hall

        private int gatesShown = GatesUntold;   // what the loaded gates were last told: the open bits, or GatesFree
        private int gatesUnseen;                // gates that opened in play with the camera elsewhere: GateGlance shows their rope fall once
        private int gatesMissed;                // gates already reported as having no object in their loaded hall

        /// <summary>
        /// Sets every loaded gate to what the story says. Outside a story session of the approved story
        /// (tour, old story, title screen, a story the quest has not adopted) every gate is open. Inside
        /// one a gate is open exactly when its bit is set; a gate whose id is not 0 to 4 stays SHUT and
        /// is reported: a rope may fail closed, never open. Never throws, and one bad gate does not keep
        /// the others from being told.
        /// </summary>
        partial void GatesApply()
        {
            bool hold = GatesHold;
            int open = hold ? story.gates & GatesAll : GatesFree;
            // A session start and a jump place the visitor behind ink, and at the title nothing is in play:
            // no rope is shown falling then, whatever it looked like before.
            bool placing = busy || !running;
            int found = 0;
            foreach (var gate in FindObjectsByType<MuseumGate>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                try
                {
                    bool numbered = gate.gate >= 0 && gate.gate < Quest.GateCount;
                    if (numbered) found |= 1 << gate.gate;
                    bool free = !hold || numbered && (open & 1 << gate.gate) != 0;
                    gate.Set(free);
                    if (placing) gate.Settle();
                    if (!hold || gate.Reported) continue;
                    if (!numbered)
                    {
                        gate.Reported = true;
                        Debug.LogError($"MuseumGate \"{gate.name}\" has no GateId (gate = {gate.gate}) and stays shut.", gate);
                    }
                    else if (!free && !gate.Holds)
                    {
                        gate.Reported = true;
                        Debug.LogError($"MuseumGate \"{gate.name}\" ({(GateId)gate.gate}) is shut but cannot hold: its blocker is missing, a trigger or switched off with its object.", gate);
                    }
                }
                catch (Exception e) { Debug.LogException(e); }
            }
            // A rope that fell in play is remembered until a camera has shown it; a placement starts afresh.
            if (!hold || placing) gatesUnseen = 0;
            else if (gatesShown >= 0) gatesUnseen |= open & ~gatesShown;
            gatesShown = open;
            if (!hold) return;
            // A closed gate whose hall is loaded must stand in it. Said once per gate: the rules still keep
            // the route, the sites and every placement behind it, but nothing stops a walking body there.
            for (int g = 0; g < Quest.Gates.Length; g++)
            {
                int bit = 1 << g;
                if ((open & bit) != 0 || (found & bit) != 0 || (gatesMissed & bit) != 0 || !rooms.ContainsKey(Quest.Gates[g].Hall)) continue;
                gatesMissed |= bit;
                Debug.LogWarning($"Gate {Quest.Gates[g].Id} is closed, but hall {Quest.Gates[g].Hall} is loaded without a MuseumGate for it: its opening is not blocked.");
            }
        }

        /// <summary>
        /// Every frame of a story session of the approved story. Keeps the loaded gates true to the
        /// Journey, and opens a closed gate whose needs are held: at once if the table says so,
        /// otherwise when the visitor walks up to its opening.
        /// </summary>
        partial void GatesTick(float seconds, bool modalOpen, bool free)
        {
            bool hold = GatesHold;
            // Level triggered (rules K7 and K10): whoever changed the Journey's gates, and whether or not
            // they said so, the ropes follow. Not while a jump or a session start is placing the visitor
            // (busy): that routine tells the gates itself behind full ink, with the body off and before
            // the visitor is set down (story specification C, "re-closing under the capsule"). Gates shut again only
            // through a level restart or level select, and both go through such a routine.
            if (!busy && (hold ? story.gates & GatesAll : GatesFree) != gatesShown) GatesApply();
            if (!free || !hold) return;
            Vector3 feet = transform.position;
            int last = route.samples.Length - 1;
            for (int g = 0; g < Quest.Gates.Length; g++)
            {
                var gate = Quest.Gates[g];
                if (Quest.Open(story, gate.Id) || !Quest.Unlocks(story, gate.Id)) continue;
                bool near = false;
                if (!gate.AtOnce)
                {
                    // RoutePoint is 1.25 m above the floor of its sample.
                    Vector3 gap = RoutePoint(Mathf.Clamp(gate.First, 0, last)) - feet;
                    near = Mathf.Abs(gap.y - 1.25f) < GatesStorey && gap.x * gap.x + gap.z * gap.z < GatesReach * GatesReach;
                    if (!near) continue;
                }
                if (!OpenGate(gate.Id)) continue;
                // The visitor is standing at it: the rope has been seen falling.
                if (near) gatesUnseen &= ~(1 << g);
                // One gate a frame, so one banner a frame.
                return;
            }
        }

        /// <summary>
        /// For a scripted scene (yield return GateGlance(id)): makes sure the gate's hall is loaded, cuts
        /// the camera to the gate's stand looking through the opening, holds for a beat and leaves the
        /// camera there; the scene's end gives it back (ReleaseStage). Nuri Hoca's scene uses it to show
        /// the archive rope drop: a gate that opened in play while the camera was elsewhere lets its rope
        /// fall once more in this shot. If the hall cannot be loaded there is no shot.
        /// </summary>
        internal IEnumerator GateGlance(GateId id)
        {
            int g = (int)id;
            if (g < 0 || g >= Quest.Gates.Length) yield break;
            var gate = Quest.Gates[g];
            // The hall is loaded by a coroutine of its own and only waited for here. A scripted moment can be
            // stopped at any yield (pause, a panel), and a load that is stopped half way would leave the hall
            // listed as loading for good: no hall change and no jump into it ever again.
            if (!rooms.ContainsKey(gate.Hall))
            {
                if (!loading.Contains(gate.Hall)) StartCoroutine(LoadRoom(gate.Hall));
                for (float limit = Time.unscaledTime + GatesLoadPatience; !rooms.ContainsKey(gate.Hall) && loading.Contains(gate.Hall) && Time.unscaledTime < limit;)
                {
                    TendStage();
                    yield return null;
                }
            }
            if (!rooms.ContainsKey(gate.Hall)) yield break;
            int last = route.samples.Length - 1;
            var stand = route.samples[Mathf.Clamp(gate.Stand, 0, last)];
            Vector3 toward = RoutePoint(Mathf.Clamp(gate.First, 0, last)) - stand.Eye;
            if (toward.sqrMagnitude < .01f) toward = stand.Look - stand.Eye;
            if (toward.sqrMagnitude < .01f) toward = Vector3.forward;
            rig.Cinematic(stand.Eye, Quaternion.LookRotation(toward, Vector3.up), 50f, 0f);
            if ((gatesUnseen & 1 << g) != 0)
            {
                gatesUnseen &= ~(1 << g);
                // With reduced motion the shot simply shows the gate open.
                if (!calm)
                    foreach (var loaded in FindObjectsByType<MuseumGate>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                        if (loaded.gate == g) loaded.ShowOpening(GatesGlanceLead);
            }
            yield return MomentHold(GatesGlanceSeconds);
            // Inside a moment the camera is given back when the moment ends. Called on its own, by this.
            if (!momentActive && rig.InCinematic) rig.Release(calm ? 0f : .45f);
        }

        /// <summary>
        /// Opens a gate now: rule, scene, door sound, save, objective, the banner and a relit kandil.
        /// False, changing nothing, when it was open already, when its needs are not held (Quest.OpenGate
        /// refuses), or outside a story session of the approved story.
        /// </summary>
        internal bool OpenGate(GateId id)
        {
            // In a tour the saved story is still in memory and must not change; every gate is open there anyway.
            if (!GatesHold) return false;
            int lit = story.kandil;
            if (!Quest.OpenGate(story, id)) return false;
            GatesApply();
            MuseumSound.Play(Cue.Doors);
            Save();
            RefreshObjective();
            var text = StoryScript.Gates[(int)id];
            Banner(text.Plaque, text.Opened);
            if (story.kandil > lit) RelightKandil();
            return true;
        }
    }
}
