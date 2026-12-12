using static LastDigit.Linux.Docking.LinuxNative;

namespace LastDigit.Linux.Docking;

/// <summary>GTK: the Timeline scrollbar as thin as possible yet usable, with strong contrast on the dark bar.</summary>
internal static class LinuxScrollbarStyle
{
    private const uint PriorityApplication = 600; // GTK_STYLE_PROVIDER_PRIORITY_APPLICATION

    private const string Css = """
        scrollbar slider { min-width: 4px; min-height: 4px; background-color: #E6E6EA; border-radius: 2px; }
        scrollbar slider:hover { background-color: #FFFFFF; }
        scrollbar slider:active { background-color: #C084FC; }
        scrollbar trough { background-color: rgba(0, 0, 0, 0.3); }
        """;

    private static bool _applied;

    public static void Apply(nint display)
    {
        if (_applied || display == 0)
            return;
        _applied = true;
        var provider = gtk_css_provider_new();
        gtk_css_provider_load_from_string(provider, Css);
        gtk_style_context_add_provider_for_display(display, provider, PriorityApplication);
    }
}
