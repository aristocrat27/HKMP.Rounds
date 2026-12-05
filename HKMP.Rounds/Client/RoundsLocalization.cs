using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace HKMP.Rounds.Client
{
    internal static class RoundsLocalization
    {
        private const string ResourceName = "HKMP.Rounds.Resources.localization.json";

        private static readonly Dictionary<string, string> Russian = LoadRussian();
        private static readonly Dictionary<string, string> English = BuildEnglish();

        private static Dictionary<string, string> LoadRussian()
        {
            try
            {
                using (Stream stream = typeof(RoundsLocalization).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (stream == null)
                    {
                        throw new FileNotFoundException(
                            "The embedded localization resource was not found.",
                            ResourceName);
                    }

                    using (StreamReader reader = new StreamReader(stream))
                    {
                        Dictionary<string, string> translations =
                            JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd());

                        if (translations == null)
                        {
                            throw new InvalidDataException("The localization resource is empty or invalid.");
                        }

                        return new Dictionary<string, string>(translations, StringComparer.Ordinal);
                    }
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Rounds] Failed to load localization resource: " + exception);
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        private static Dictionary<string, string> BuildEnglish()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in Russian)
            {
                if (!result.ContainsKey(pair.Value))
                {
                    result.Add(pair.Value, pair.Key);
                }
            }

            return result;
        }

        private static string _language = "en";

        public static string Language
        {
            get { return _language; }
        }

        public static void SetLanguage(string language)
        {
            _language = string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
        }

        public static string Translate(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string translated;
            if (string.Equals(_language, "ru", StringComparison.Ordinal))
            {
                if (Russian.TryGetValue(value, out translated))
                {
                    return translated;
                }

                translated = TranslateFragments(value, true);
                if (!string.Equals(translated, value, StringComparison.Ordinal))
                {
                    return translated;
                }

                return value;
            }

            if (English.TryGetValue(value, out translated))
            {
                return translated;
            }

            if (Russian.ContainsKey(value))
            {
                return value;
            }

            translated = TranslateFragments(value, false);
            if (!string.Equals(translated, value, StringComparison.Ordinal))
            {
                return translated;
            }

            return value;
        }

        private static string TranslateFragments(string value, bool russian)
        {
            string result = value;
            KeyValuePair<string, string>[] pairs = (russian ? Russian : English)
                .Where(pair => pair.Key.Length >= 8 || IsShortFragment(pair.Key))
                .OrderByDescending(pair => pair.Key.Length)
                .ToArray();

            for (int i = 0; i < pairs.Length; i++)
            {
                string from = pairs[i].Key;
                string to = pairs[i].Value;
                if (!string.IsNullOrEmpty(from) &&
                    result.IndexOf(from, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result = ReplaceIgnoreCase(result, from, to);
                }
            }

            return result;
        }

        private static bool IsShortFragment(string value)
        {
            return string.Equals(value, " wins", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " побед", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " at ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " в ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " must be a whole number.", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " должно быть целым числом.", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " must be between ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " должно быть в диапазоне от ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " and ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, " до ", StringComparison.OrdinalIgnoreCase);
        }

        private static string ReplaceIgnoreCase(string source, string oldValue, string newValue)
        {
            int index = source.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return source;
            }

            return source.Substring(0, index) + newValue +
                   ReplaceIgnoreCase(source.Substring(index + oldValue.Length), oldValue, newValue);
        }
    }
}
