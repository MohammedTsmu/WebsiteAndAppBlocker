using System.Globalization;
using System.Windows;

namespace Locker.App;

static class Texts
{
    public static string Language { get; private set; } = "en";
    public static bool Arabic => Language == "ar";
    // Gregorian dates and Western digits everywhere, whatever Windows is set to.
    static CultureInfo Culture => CultureInfo.GetCultureInfo(Arabic ? "ar-IQ" : "en-US");

    public static void Use(string language)
    {
        Language = language == "ar" ? "ar" : "en";
        var all = Application.Current.Resources.MergedDictionaries;
        all[0] = new ResourceDictionary { Source = new Uri($"/Locker.App;component/Text/{Language}.xaml", UriKind.Relative) };
    }

    public static string Get(string key, params object[] args)
    {
        var text = Application.Current.TryFindResource(key) as string ?? key;
        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }

    public static string Error(string? code) => Application.Current.TryFindResource("err_" + code) as string ?? Get("err_unknown");

    public static string Day(DayOfWeek day) => Culture.DateTimeFormat.GetDayName(day);

    public static string When(DateTime t)
    {
        var day = t.Date == DateTime.Today ? (Arabic ? "اليوم" : "today") : t.Date == DateTime.Today.AddDays(1) ? (Arabic ? "غدًا" : "tomorrow") : Day(t.DayOfWeek);
        return $"{day} {t.ToString("H:mm", CultureInfo.InvariantCulture)}";
    }

    public static string Clock(int seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60:00}:{seconds % 60:00}";

    static string Count(int n, string one, string two, string few, string many) => n switch { 1 => one, 2 => two, >= 3 and <= 10 => $"{n} {few}", _ => $"{n} {many}" };

    /// <summary>For sentences. In Arabic the form used after "in", "after" and "for".</summary>
    public static string Minutes(int n) => Arabic ? Count(n, "دقيقة واحدة", "دقيقتين", "دقائق", "دقيقة") : n == 1 ? "1 minute" : $"{n} minutes";
    public static string Times(int n) => Arabic ? Count(n, "مرة واحدة", "مرتين", "مرات", "مرة") : $"{n} times";

    public static string Hours(int n) => Arabic
        ? n switch { 1 => "ساعة واحدة", 2 => "ساعتان", >= 3 and <= 10 => $"{n} ساعات", _ => $"{n} ساعة" }
        : n == 1 ? "1 hour" : $"{n} hours";

    public static string Days(int n) => Arabic ? Count(n, "يومًا واحدًا", "يومين", "أيام", "يومًا") : n == 1 ? "1 day" : $"{n} days";

    /// <summary>Two hours of the day in words: "9 to 11 at night".</summary>
    public static string Between(int from, int to)
    {
        static int Twelve(int h) => h % 12 == 0 ? 12 : h % 12;
        if (!Arabic) return $"{Twelve(from)} {(from % 24 < 12 ? "am" : "pm")} to {Twelve(to)} {(to % 24 < 12 ? "am" : "pm")}";
        var part = to switch { < 5 => "بعد منتصف الليل", < 12 => "صباحًا", < 16 => "ظهرًا", < 20 => "مساءً", _ => "ليلًا" };
        return $"من {Twelve(from)} إلى {Twelve(to)} {part}";
    }

    public static string LockCount(int n) => Arabic
        ? n switch { 0 => "لا توجد خزائن مفعّلة", 1 => "أقفل خزانة واحدة", 2 => "أقفل خزانتين", <= 10 => $"أقفل {n} خزائن", _ => $"أقفل {n} خزانة" }
        : n switch { 0 => "No lockers turned on", 1 => "Lock 1 locker", _ => $"Lock {n} lockers" };
}
