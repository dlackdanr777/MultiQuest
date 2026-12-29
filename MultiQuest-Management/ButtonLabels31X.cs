using System.Globalization;
using System.Resources;

namespace MultiQuest_Management;

public static class ButtonLabels31X
{
    private static readonly ResourceManager Resources = new(
        "MultiQuest_Management.Labels.Buttons31X",
        typeof(ButtonLabels31X).Assembly);

    public static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) ??
        Resources.GetString(key, CultureInfo.GetCultureInfo("ko")) ??
        key;

    public static string Format(string key, int count) =>
        string.Format(
            CultureInfo.CurrentUICulture,
            Get(key),
            count);

    public static string Brand => Get(nameof(Brand));
    public static string ProgramTitle => Get(nameof(ProgramTitle));
    public static string Fold => Get(nameof(Fold));
    public static string XR => Get(nameof(XR));
    public static string Coding => Get(nameof(Coding));
    public static string Language => Get(nameof(Language));
    public static string Farm => Get(nameof(Farm));
    public static string Activity => Get(nameof(Activity));
    public static string Brain => Get(nameof(Brain));
    public static string Expand => Get(nameof(Expand));
    public static string LaunchAll => Get(nameof(LaunchAll));
    public static string StopAll => Get(nameof(StopAll));
    public static string Laptop => Get(nameof(Laptop));
    public static string Display => Get(nameof(Display));
    public static string Zoom => Get(nameof(Zoom));
    public static string Simple => Get(nameof(Simple));
    public static string Battery => Get(nameof(Battery));
    public static string Registration => Get(nameof(Registration));
    public static string Catalog => Get(nameof(Catalog));
    public static string Search => Get(nameof(Search));
    public static string Help => Get(nameof(Help));
    public static string Reconnect => Get(nameof(Reconnect));
    public static string Fullscreen => Get(nameof(Fullscreen));
    public static string Menu => Get(nameof(Menu));
    public static string Reselect => Get(nameof(Reselect));
    public static string AllDevices => Get(nameof(AllDevices));
    public static string Board => Get(nameof(Board));
    public static string LaunchSelected => Get(nameof(LaunchSelected));
    public static string StopSelected => Get(nameof(StopSelected));
    public static string CheckTargets => Get(nameof(CheckTargets));
    public static string Back => Get(nameof(Back));
    public static string Close => Get(nameof(Close));
    public static string ShowWindow => Get(nameof(ShowWindow));
    public static string LaunchOne => Get("LaunchOne");
    public static string StopOne => Get("StopOne");
}
