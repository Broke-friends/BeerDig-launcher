global using static BigDig.Lang;
using System.Globalization;

namespace BigDig {
// Both texts stand next to each other in the code, so a new one cannot be added without its translation.
static class Lang {
    public static bool Russian=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
    public static string L(string russian,string english)=>Russian?russian:english;
}
}
