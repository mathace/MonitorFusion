using System.Globalization;
using System.Text.Json;

namespace MonitorFusion.Core;

/// <summary>
/// Translates the user interface. Texts are written in English in the code and XAML; the English
/// text is the key, and the chosen language's dictionary (an embedded JSON file, for example
/// <c>Resources/hu.json</c>) gives the translation. A text that is not in the dictionary is shown
/// in English.
/// </summary>
public static class Loc
{
    /// <summary>Languages offered in the settings: code and own name. English is the default; "" follows Windows.</summary>
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"),
        ("hu", "Magyar"),
        ("", "Automatic (Windows language)"),
    };

    private static Dictionary<string, string> _texts = new();
    private static HashSet<string> _values = new();

    /// <summary>The language in use ("en" when no translation is loaded).</summary>
    public static string Current { get; private set; } = "en";

    /// <summary>Texts asked for that the dictionary does not have (only collected when <see cref="CollectMissing"/> is set).</summary>
    public static readonly HashSet<string> Missing = new();
    public static bool CollectMissing { get; set; }

    /// <summary>Chooses the language: "en", "hu", or "" / null for the Windows display language.</summary>
    public static void SetLanguage(string? code)
    {
        if (string.IsNullOrEmpty(code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        _texts = Load(code) ?? new Dictionary<string, string>();
        _values = _texts.Values.ToHashSet();
        Current = _texts.Count > 0 ? code : "en";
    }

    /// <summary>Whether texts are translated at all (false for English).</summary>
    public static bool IsActive => _texts.Count > 0;

    /// <summary>The translation of an English text, or the text itself.</summary>
    public static string T(string english)
    {
        if (_texts.Count == 0 || string.IsNullOrEmpty(english)) return english;
        if (_texts.TryGetValue(english, out var t)) return t;
        if (CollectMissing && english.Any(char.IsLetter) && !_values.Contains(english)) lock (Missing) Missing.Add(english);
        return english;
    }

    /// <summary>Whether the dictionary has this exact text (used when translating finished controls).</summary>
    public static bool TryTranslate(string english, out string translated)
    {
        if (_texts.Count > 0 && _texts.TryGetValue(english, out var t)) { translated = t; return true; }
        if (CollectMissing && _texts.Count > 0 && english.Any(char.IsLetter) && !_values.Contains(english)) lock (Missing) Missing.Add(english);
        translated = english;
        return false;
    }

    /// <summary>Translates a format text ("{0} windows") and fills it in.</summary>
    public static string F(string englishFormat, params object?[] args)
        => string.Format(CultureInfo.CurrentCulture, T(englishFormat), args);

    /// <summary>All texts of the current dictionary (for checks).</summary>
    public static IReadOnlyDictionary<string, string> Texts => _texts;

    private static Dictionary<string, string>? Load(string code)
    {
        if (code == "en") return null;
        var asm = typeof(Loc).Assembly;
        string? name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith($".Resources.{code}.json", StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;
        using var stream = asm.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
    }
}
