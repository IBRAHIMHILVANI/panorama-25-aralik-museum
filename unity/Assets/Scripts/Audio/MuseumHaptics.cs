using System;
using System.Reflection;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Short vibration pulses on Android phones. The Android bridge classes live in an
    /// optional engine module, so they are reached by name: where the module or the
    /// vibrator is missing every call quietly does nothing.
    /// </summary>
    internal static class MuseumHaptics
    {
        private static readonly long[] Milliseconds = { 12, 22, 38 };
        private static readonly int[] Amplitude = { 70, 140, 255 };
        private const string BridgeAssembly = ", UnityEngine.AndroidJNIModule";

        private static bool prepared, modern;
        private static object vibrator, effects;
        private static MethodInfo call, callStaticObject;
        private static float lastPulse;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() { prepared = false; vibrator = effects = null; call = callStaticObject = null; lastPulse = 0; }

        public static void Pulse(int strength)
        {
            if (Application.platform != RuntimePlatform.Android) return;
            // Pulses closer together than this blur into one buzz and drain the battery.
            if (Time.unscaledTime - lastPulse < .05f) return;
            lastPulse = Time.unscaledTime;
            strength = Mathf.Clamp(strength, 0, 2);
            try
            {
                if (!prepared) Prepare();
                if (vibrator == null)
                {
                    // Without the bridge only the system's long buzz is available; keep it for the heaviest moments.
                    // This call also has a second job: a script that names Handheld.Vibrate is what makes the
                    // Android build declare the VIBRATE permission the short pulses need.
#if UNITY_ANDROID || UNITY_IOS
                    if (strength == 2) Handheld.Vibrate();
#endif
                    return;
                }
                if (modern)
                {
                    try
                    {
                        object effect = callStaticObject.Invoke(effects, new object[] { "createOneShot", new object[] { Milliseconds[strength], Amplitude[strength] } });
                        call.Invoke(vibrator, new object[] { "vibrate", new[] { effect } });
                        return;
                    }
                    catch (Exception) { modern = false; }
                }
                call.Invoke(vibrator, new object[] { "vibrate", new object[] { Milliseconds[strength] } });
            }
            catch (Exception)
            {
                // A phone that refuses once will refuse again: stop asking.
                vibrator = null;
            }
        }

        private static void Prepare()
        {
            prepared = true;
            var javaObject = Type.GetType("UnityEngine.AndroidJavaObject" + BridgeAssembly);
            var javaClass = Type.GetType("UnityEngine.AndroidJavaClass" + BridgeAssembly);
            if (javaObject == null || javaClass == null) return;
            MethodInfo getStatic = null, callObject = null;
            foreach (var method in javaObject.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                var parameters = method.GetParameters();
                if (parameters.Length == 0 || parameters[0].ParameterType != typeof(string)) continue;
                // Only the (name, params object[]) forms are wanted; newer engines add array overloads beside them.
                bool variadic = parameters.Length == 2 && parameters[1].ParameterType == typeof(object[]);
                bool returns = method.IsGenericMethodDefinition && method.ReturnType != typeof(void);
                if (method.Name == "Call" && variadic && !method.IsGenericMethodDefinition) call = method;
                else if (method.Name == "Call" && variadic && returns) callObject = method.MakeGenericMethod(javaObject);
                else if (method.Name == "CallStatic" && variadic && returns) callStaticObject = method.MakeGenericMethod(javaObject);
                else if (method.Name == "GetStatic" && parameters.Length == 1 && returns) getStatic = method.MakeGenericMethod(javaObject);
            }
            if (call == null || callObject == null || callStaticObject == null || getStatic == null) return;
            object player = Activator.CreateInstance(javaClass, "com.unity3d.player.UnityPlayer");
            object activity = getStatic.Invoke(player, new object[] { "currentActivity" });
            vibrator = callObject.Invoke(activity, new object[] { "getSystemService", new object[] { "vibrator" } });
            try
            {
                effects = Activator.CreateInstance(javaClass, "android.os.VibrationEffect");
                modern = effects != null;
            }
            catch (Exception) { modern = false; }
        }
    }
}
