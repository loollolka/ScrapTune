using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace ScrapTune;

/// <summary>
/// Interface language. Every visible text sits in the code as a pair: Loc.T("русский", "English").
/// English is the default. The language is picked once at startup (Settings → Language: English, Russian or
/// the same as in Windows); changing it takes a restart.
/// Dates and times always follow the Windows regional settings of the person running the program.
/// </summary>
public static class Loc
{
    public static bool En { get; private set; }

    /// <summary>"ru" or "en".</summary>
    public static string Code => En ? "en" : "ru";

    /// <param name="setting">"ru", "en", "auto" to follow Windows; null or anything else means English.</param>
    public static void Init(string? setting)
    {
        En = setting switch
        {
            "ru" => false,
            "auto" => !IsRussianWindows(),
            _ => true,
        };
        // WPF bindings format dates with en-US unless told otherwise; use the user's own regional settings.
        try
        {
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
        }
        catch (ArgumentException)
        {
            // already set (a second Init in tests)
        }
    }

    static bool IsRussianWindows() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "uk" or "be" or "kk";

    public static string T(string ru, string en) => En ? en : ru;
}

/// <summary>XAML: Text="{l:T Ru='Сохранить', En='Save'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public string Ru { get; set; } = "";
    public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Ru, En);
}
