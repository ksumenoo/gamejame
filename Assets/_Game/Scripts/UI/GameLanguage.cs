using System.Collections.Generic;
using UnityEngine;

namespace Jam
{
    public static class GameLanguage
    {
        const string Preference = "Jam.TextLanguage";
        static bool? english;
        static Dictionary<string, string> translations;
        static readonly Dictionary<string, string> russianBindings = new();
        static readonly Dictionary<string, string> resolved = new();
        public static void InvalidateControls() => resolved.Clear();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetLanguage()
        {
            english = null;
            InvalidateControls();
        }

        public static bool English
        {
            get
            {
                if (!english.HasValue)
                    english = GamePrefs.GetInt(Preference, Application.systemLanguage == SystemLanguage.Russian ? 0 : 1) != 0;
                return english.Value;
            }
        }

        internal static void SetExhibitionLanguage()
        {
            GamePrefs.SetInt(Preference, 0);
            ResetLanguage();
            GameControls.ClearLabels();
        }

        public static void Toggle()
        {
            english = !English;
            GameControls.ClearLabels();
            InvalidateControls();
            GamePrefs.SetInt(Preference, English ? 1 : 0);
            GamePrefs.Save();
        }

        public static string Get(string original)
        {
            if (string.IsNullOrEmpty(original)) return original;
            if (translations == null)
            {
                translations = new Dictionary<string, string>(System.StringComparer.Ordinal);
                var table = Resources.Load<TextAsset>("Text/english");
                if (!table) Debug.LogError("Missing English translation table.");
                else foreach (string row in table.text.Split('\n'))
                {
                    var cells = row.TrimEnd('\r').Split('\t');
                    if (cells.Length < 2) continue;
                    var key = cells[0].Replace("\\n", "\n");
                    translations.Add(key, cells[1].Replace("\\n", "\n"));
                    if (cells.Length > 2) russianBindings.Add(key, cells[2].Replace("\\n", "\n"));
                }
            }
            var tableForLanguage = English ? translations : russianBindings;
            if (!tableForLanguage.TryGetValue(original, out var value)) return original;
            if (!value.Contains("%")) return value;
            if (resolved.TryGetValue(original, out var cached)) return cached;
            for (int i = 0; i < GameControls.Bindings.Length; i++)
            {
                var id = (Command)i;
                var token = "%" + id + "%";
                if (value.Contains(token)) value = value.Replace(token, GameControls.Label(id));
            }
            return resolved[original] = value;
        }
    }
}
