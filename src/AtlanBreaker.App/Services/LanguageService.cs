using System;
using System.Windows;

namespace AtlanBreaker.App.Services
{
    // FA (default) / EN, persisted under settings "lang" exactly like the
    // WinForms host. Views set FlowDirection from IsFa; ViewModels refresh
    // their localized strings on Changed.
    public class LanguageService
    {
        readonly SettingsStore settings;

        public bool IsFa { get; private set; }

        public event Action Changed;

        public LanguageService(SettingsStore settingsStore)
        {
            settings = settingsStore;
            IsFa = settings.GetStr("lang", "fa") != "en";
            UiText.IsFa = IsFa;
        }

        public void SetFa(bool fa)
        {
            IsFa = fa;
            UiText.IsFa = fa;
            settings.Set("lang", fa ? "fa" : "en");
            settings.Save();
            ApplyToWindows();
            if (Changed != null) Changed();
        }

        public static FlowDirection FlowDirectionFor(bool isFa)
        {
            return isFa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }

        public void ApplyToWindows()
        {
            foreach (Window w in Application.Current.Windows)
            {
                if (w.Content is FrameworkElement fe) fe.FlowDirection = FlowDirectionFor(IsFa);
            }
        }
    }
}
