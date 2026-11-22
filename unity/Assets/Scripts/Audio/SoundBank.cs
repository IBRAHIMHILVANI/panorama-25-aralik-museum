using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The clip bank behind <see cref="MuseumSound"/>. The game ships no audio files:
    /// every clip is rendered from a recipe in <see cref="SoundRecipes"/> the first time
    /// it is asked for, on one low-priority worker thread, and handed to Unity on the
    /// main thread a clip at a time so no frame ever waits for sound.
    /// </summary>
    internal static class SoundBank
    {
        private const byte Idle = 0, Queued = 1, Rendered = 2, Ready = 3;

        private static readonly object Gate = new();
        private static readonly byte[] State = new byte[SoundRecipes.Count];
        private static readonly int[] Urgency = new int[SoundRecipes.Count];
        private static readonly float[][] Samples = new float[SoundRecipes.Count][];
        private static readonly AudioClip[] Clips = new AudioClip[SoundRecipes.Count];
        private static readonly List<int> Waiting = new();
        private static readonly Queue<int> Finished = new();
        private static Thread worker;
        private static AutoResetEvent wake;
        // Bumped whenever the worker must retire; a worker only serves the generation it was started in.
        private static volatile int generation;
        private static bool threaded = true;

        /// <summary>Forgets everything when play starts, so clips from an earlier editor session are never reused.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Shutdown();
            lock (Gate)
            {
                Array.Clear(State, 0, State.Length);
                Array.Clear(Samples, 0, Samples.Length);
                Array.Clear(Clips, 0, Clips.Length);
                Waiting.Clear(); Finished.Clear();
            }
            threaded = true;
        }

        /// <summary>
        /// The clip if it is ready, otherwise null after queueing it. Lower
        /// <paramref name="urgency"/> renders sooner (0 interface, 1 footsteps, 2 the hall being entered, 3 the rest).
        /// </summary>
        public static AudioClip Get(int id, int urgency = 3)
        {
            var clip = Clips[id];
            if (clip) return clip;
            Request(id, urgency);
            return null;
        }

        public static void Request(int id, int urgency = 3)
        {
            lock (Gate)
            {
                if (State[id] == Queued) { if (urgency < Urgency[id]) Urgency[id] = urgency; return; }
                if (State[id] != Idle) return;
                State[id] = Queued; Urgency[id] = urgency;
                Waiting.Add(id);
            }
            if (threaded) StartWorker();
            wake?.Set();
        }

        /// <summary>True once the clip exists and can be played.</summary>
        public static bool Has(int id) => Clips[id];

        /// <summary>
        /// Frees a large clip that is no longer playing; it is rendered again if the visitor returns.
        /// False while its render is under way: ask again on a later frame.
        /// </summary>
        public static bool Release(int id)
        {
            lock (Gate)
            {
                if (State[id] == Queued)
                {
                    // Not started yet: take it off the list. One the worker already holds has to land first.
                    if (!Waiting.Remove(id)) return false;
                    State[id] = Idle;
                    return true;
                }
                if (State[id] == Rendered) return false;
                State[id] = Idle;
            }
            if (Clips[id]) UnityEngine.Object.Destroy(Clips[id]);
            Clips[id] = null;
            return true;
        }

        /// <summary>
        /// Drops every finished clip. Unity empties script-made clips when the audio output
        /// changes (headphones, a new default device); each is rendered again when next asked for.
        /// </summary>
        public static void Forget()
        {
            for (int id = 0; id < Clips.Length; id++)
            {
                lock (Gate)
                {
                    if (State[id] != Ready) continue;
                    State[id] = Idle;
                }
                if (Clips[id]) UnityEngine.Object.Destroy(Clips[id]);
                Clips[id] = null;
            }
        }

        /// <summary>
        /// Main thread, once a frame: turns at most one finished render into an AudioClip.
        /// Without threads (or if the worker could not start) it also renders one clip here.
        /// </summary>
        public static void Pump()
        {
            if (!threaded)
            {
                int next = TakeNext();
                if (next >= 0) RenderOne(next, generation);
            }
            int id; float[] data;
            lock (Gate)
            {
                if (Finished.Count == 0) return;
                id = Finished.Dequeue();
                data = Samples[id]; Samples[id] = null;
            }
            var clip = AudioClip.Create(SoundRecipes.Name(id), data.Length, 1, SoundForge.Rate, false);
            clip.SetData(data, 0);
            Clips[id] = clip;
            lock (Gate) State[id] = Ready;
        }

        public static void Shutdown()
        {
            generation++;
            wake?.Set();
            worker = null;
        }

        private static void StartWorker()
        {
            if (worker != null) return;
            try
            {
                wake = new AutoResetEvent(true);
                var signal = wake;
                int serving = generation;
                var thread = new Thread(() => Work(signal, serving)) { IsBackground = true, Name = "Museum sound" };
                // Rendering should never compete with the frame; where the system refuses the hint, normal priority still works.
                try { thread.Priority = System.Threading.ThreadPriority.BelowNormal; }
                catch (Exception) { }
                thread.Start();
                worker = thread;
            }
            catch (Exception)
            {
                // Platforms without threads fall back to one render per frame in Pump.
                worker = null; threaded = false;
            }
        }

        private static void Work(AutoResetEvent signal, int serving)
        {
            while (generation == serving)
            {
                int id = TakeNext();
                if (id < 0) { signal.WaitOne(500); continue; }
                RenderOne(id, serving);
            }
        }

        private static int TakeNext()
        {
            lock (Gate)
            {
                int best = -1;
                for (int i = 0; i < Waiting.Count; i++)
                    if (best < 0 || Urgency[Waiting[i]] < Urgency[Waiting[best]]) best = i;
                if (best < 0) return -1;
                int id = Waiting[best];
                Waiting.RemoveAt(best);
                return id;
            }
        }

        private static void RenderOne(int id, int serving)
        {
            float[] data;
            try { data = SoundRecipes.Render(id); }
            catch (Exception problem)
            {
                // A recipe must never take the game down: play silence for this sound instead.
                Debug.LogException(problem);
                data = new float[64];
            }
            lock (Gate)
            {
                // A render that outlived its play session belongs to nobody: the bank has been cleared since.
                if (serving != generation) return;
                Samples[id] = data; State[id] = Rendered;
                Finished.Enqueue(id);
            }
        }
    }
}
