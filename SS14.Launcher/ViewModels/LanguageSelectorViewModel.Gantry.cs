// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;

namespace SS14.Launcher.ViewModels;

public sealed partial class LanguageSelectorViewModel
{
    /// <summary>
    /// The language chosen in the list. It applies once it is saved, because the whole window is built again then.
    /// </summary>
    public LanguageSelectorLanguageViewModel SelectedLanguage
    {
        get
        {
            if (_configValue == null)
                UpdateSelectedOnOpen();

            return Languages.FirstOrDefault(l => l.IsChecked) ?? _systemDefaultLanguage;
        }
        set
        {
            foreach (var language in Languages)
            {
                language.IsChecked = language == value;
            }

            OnPropertyChanged();
        }
    }
}
