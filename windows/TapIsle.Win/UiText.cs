using System.Globalization;

namespace TapIsle
{
    internal static class UiText
    {
        public static bool English { get; private set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";

        public static void Configure(string language)
        {
            English = language == "en" || (language != "zh" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh");
        }

        public static string T(string zh, string en) { return English ? en : zh; }
    }
}
