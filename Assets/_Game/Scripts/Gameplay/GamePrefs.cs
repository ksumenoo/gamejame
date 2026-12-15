using System;
using System.Collections.Generic;
using UnityEngine;

namespace Jam
{
    // Exhibition sessions are intentionally volatile, including JPEGs and bindings.
    // Never fall through to the owner's preferences on a missing session key.
    internal static class GamePrefs
    {
        static Dictionary<string, object> session;
        internal static bool Exhibition => session != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        {
            session = null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Array.Exists(Environment.GetCommandLineArgs(),
                    arg => string.Equals(arg, "-exhibition", StringComparison.OrdinalIgnoreCase)))
                BeginSession();
#elif UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool("Jam.PreviewExhibition", false))
            {
                UnityEditor.SessionState.EraseBool("Jam.PreviewExhibition");
                BeginSession();
            }
#endif
        }

        static void BeginSession()
        {
            session = new Dictionary<string, object>();
            GameLanguage.SetExhibitionLanguage();
        }

        internal static void ResetVisitor()
        {
            if (!Exhibition) return;
            BeginSession();
            Gameplay.GameSettings.ResetStatics();
            GameControls.RestoreDefaults();
            Gameplay.SaveGame.PendingRestore = false;
        }

        static T Read<T>(string key, T fallback) =>
            session.TryGetValue(key, out var value) && value is T typed ? typed : fallback;

        internal static bool HasKey(string key) => Exhibition ? session.ContainsKey(key) : PlayerPrefs.HasKey(key);
        internal static int GetInt(string key, int fallback = 0) =>
            Exhibition ? Read(key, fallback) : PlayerPrefs.GetInt(key, fallback);
        internal static float GetFloat(string key, float fallback = 0f) =>
            Exhibition ? Read(key, fallback) : PlayerPrefs.GetFloat(key, fallback);
        internal static string GetString(string key, string fallback = "") =>
            Exhibition ? Read(key, fallback) : PlayerPrefs.GetString(key, fallback);

        internal static void SetInt(string key, int value)
        {
            if (Exhibition) session[key] = value;
            else PlayerPrefs.SetInt(key, value);
        }

        internal static void SetFloat(string key, float value)
        {
            if (Exhibition) session[key] = value;
            else PlayerPrefs.SetFloat(key, value);
        }

        internal static void SetString(string key, string value)
        {
            if (Exhibition) session[key] = value;
            else PlayerPrefs.SetString(key, value);
        }

        internal static void DeleteKey(string key)
        {
            if (Exhibition) session.Remove(key);
            else PlayerPrefs.DeleteKey(key);
        }

        internal static void Save()
        {
            if (!Exhibition) PlayerPrefs.Save();
        }
    }
}