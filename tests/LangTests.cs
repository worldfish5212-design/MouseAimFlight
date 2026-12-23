// Checks of plugin\src\Lang.cs: on which Windows the mod's texts are in Chinese, and that the setting overrules it.
using System;
using MouseAimFlight;

internal static class LangTests
{
    public static void Run(Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("Language of the texts:");
        // Windows language ids: Chinese as such, in Taiwan, China, Hong Kong, Singapore and Macao, simplified, traditional
        string wrong = "";
        foreach (int id in new int[] { 0x0004, 0x0404, 0x0804, 0x0C04, 0x1004, 0x1404, 0x7804, 0x7C04 })
            if (!Lang.IsChinese(id)) wrong += " " + id.ToString("x4");
        // English (US, UK, Australia, Canada, Hong Kong, Singapore), German, Russian, French, Japanese, Korean, Vietnamese,
        // and the other languages of China: Tibetan, Uyghur, Mongolian, Yi
        foreach (int id in new int[] { 0x0409, 0x0809, 0x0C09, 0x1009, 0x3C09, 0x4809, 0x0407, 0x0419, 0x040C, 0x0411, 0x0412, 0x042A, 0x0451, 0x0480, 0x0850, 0x0478 })
            if (Lang.IsChinese(id)) wrong += " " + id.ToString("x4");
        expect(wrong.Length == 0, "Chinese on a Chinese Windows of any country, English on every other" + (wrong.Length > 0 ? ", but not:" + wrong : ""));
        Lang.Use(TextLanguage.English);
        bool english = Lang.T("chinese", "english") == "english";
        Lang.Use(TextLanguage.Chinese);
        bool chinese = Lang.T("chinese", "english") == "chinese";
        Lang.Use(TextLanguage.Auto);
        expect(english && chinese, "the setting overrules the system");
    }
}
