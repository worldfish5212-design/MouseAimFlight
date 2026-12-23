// Lang.cs - the language of the texts the mod shows: the HUD layout window and the descriptions of the settings exist in
// Chinese and in English. The game itself speaks English only, and so do the mod's short messages in the game's message line.
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MouseAimFlight
{
    public enum TextLanguage { Auto, English, Chinese }

    internal static class Lang
    {
        private static bool chinese = SystemIsChinese();

        /// <summary>To be called before anything asks for a text (Settings.Bind).</summary>
        public static void Use(TextLanguage language)
        {
            chinese = language == TextLanguage.Auto ? SystemIsChinese() : language == TextLanguage.Chinese;
        }

        /// <summary>In Chinese for a system in Chinese and in English for every other one.</summary>
        public static string T(string inChinese, string inEnglish) { return chinese ? inChinese : inEnglish; }

        [DllImport("kernel32.dll")]
        private static extern ushort GetUserDefaultUILanguage();

        /// <summary>
        /// The language Windows is shown in. Unity's Application.systemLanguage is something else: the regional format, the way
        /// dates and numbers are written, which is often Chinese on an English Windows in China and the other way round.
        /// </summary>
        private static bool SystemIsChinese()
        {
            try
            {
                int shown = GetUserDefaultUILanguage();
                if (shown != 0) return IsChinese(shown);
            }
            catch (Exception) { }           // not there: by the regional format after all
            SystemLanguage l = Application.systemLanguage;
            return l == SystemLanguage.Chinese || l == SystemLanguage.ChineseSimplified || l == SystemLanguage.ChineseTraditional;
        }

        /// <summary>A Windows language id: its low ten bits are the language, the others the country or the script.</summary>
        internal static bool IsChinese(int windowsLanguage) { return (windowsLanguage & 0x3ff) == 0x04; }
    }
}
