using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using SunHavenAccess.Config;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// Les réglages en liste : le nom de l'option d'un côté, sa valeur qu'on change aux flèches
    /// gauche et droite.
    ///
    /// Un panneau d'options est une grille de curseurs, de cases à cocher et de listes déroulantes
    /// dont l'étiquette est posée à côté du contrôle. Retrouver quelle étiquette va avec quel
    /// contrôle demande de voir la mise en page. Or une option n'est qu'un couple : un nom et une
    /// valeur. C'est donc ainsi qu'on la présente.
    ///
    /// Deux sources dans la même liste, parce que la distinction n'intéresse personne au moment de
    /// régler quelque chose : d'abord les réglages du MOD, ensuite ceux du JEU actuellement à
    /// l'écran. Les premiers ne demandaient jusqu'ici rien de moins que d'éditer un fichier de
    /// configuration à la main.
    ///
    /// Les contrôles du jeu sont pilotés directement — cocher la case, déplacer le curseur — donc
    /// c'est le jeu lui-même qui applique et enregistre le changement, sans qu'aucune règle ne
    /// soit redupliquée ici.
    /// </summary>
    public static class SettingsMenu
    {
        /// <summary>Contrôles du jeu retenus, dans l'ordre de la liste affichée.</summary>
        private static readonly List<Selectable> _controls = new List<Selectable>();

        /// <summary>
        /// Réglages du mod, dans l'ordre de la liste affichée.
        ///
        /// Chacun se réduit à deux choses : produire son libellé complet, et passer à la valeur
        /// suivante. Les réglages ne sont donc pas tous des cases à cocher — la langue des
        /// annonces en est un à trois valeurs — sans que la liste ait à connaître leur nature.
        /// </summary>
        private static readonly List<(Func<string> Label, Action<int> Cycle)> _modSettings =
            new List<(Func<string>, Action<int>)>();

        /// <summary>Boutons du panneau (rubriques, sauvegarder et quitter…), après les réglages.</summary>
        private static readonly List<Button> _buttons = new List<Button>();

        public static void Open()
        {
            _controls.Clear();
            _modSettings.Clear();
            _buttons.Clear();

            var entries = new List<string>();

            AddLanguageSetting(entries);
            AddModSetting(entries, ModConfig.EdgeSound,
                Localization.Language.T("Bip de bord", "Edge beep"));
            AddModSetting(entries, ModConfig.TakeOverMenuArrows,
                Localization.Language.T("Navigation directionnelle du mod", "Mod directional navigation"));
            AddModSetting(entries, ModConfig.BriefMode,
                Localization.Language.T("Mode bref dans l'inventaire", "Brief mode in the inventory"));
            AddBearingSetting(entries);

            Transform panel = MajorPanel.Named("Settings");

            foreach (Selectable control in GameControls(panel))
            {
                string label = LabelOf(control);
                if (label == null) continue;
                _controls.Add(control);
                entries.Add(Describe(label, control));
            }

            // « Sauvegarder et quitter » et les rubriques Affichage et Audio sont des boutons :
            // sans ces lignes, la liste les cachait et le clavier n'y menait plus.
            if (panel != null)
            {
                foreach (Button button in panel.GetComponentsInChildren<Button>(false))
                {
                    string label = TextUtil.Clean(button.GetComponentInChildren<TMP_Text>()?.text);
                    if (!button.interactable || string.IsNullOrWhiteSpace(label)
                        || button.GetComponentInParent<TMP_Dropdown>() != null) continue;
                    _buttons.Add(button);
                    entries.Add(Localization.Language.T($"{label}, bouton", $"{label}, button"));
                }
            }

            int values = _modSettings.Count + _controls.Count;
            ListMenu.Open("Réglages", entries,
                onActivate: index =>
                {
                    if (index >= values) Press(index - values);
                    else Speak(Adjust(index, 1));
                },
                onAdjust: Adjust,
                keepOpen: index => index < values);
        }

        private static void Speak(string line)
        {
            if (line != null) TolkSpeech.Speak(line, true);
        }

        private static void Press(int index)
        {
            if (index < 0 || index >= _buttons.Count) return;
            Button button = _buttons[index];
            if (button == null) return;

            // La fenêtre d'invitation de Steam est illisible : en coopération, la nôtre.
            if (button.name.StartsWith("InviteFriends") && Info.Party.Active)
            {
                CoopMenu.OpenStatus();
                return;
            }

            bool category = button.transform.parent != null && button.transform.parent.name == "PanelButtons";
            button.onClick.Invoke();
            if (category) Open(); // la rubrique a changé : on relit ses réglages
        }

        // ------------------------------------------------------------------ Réglages du mod

        private static void AddModSetting(List<string> entries,
                                          BepInEx.Configuration.ConfigEntry<bool> setting,
                                          string label)
        {
            if (setting == null) return;

            string Describe() => Localization.Language.Pair(label, OnOff(setting.Value));

            // Une case n'a que deux états : les deux directions la basculent, plutôt que la
            // laisser immobile dans un sens.
            _modSettings.Add((Describe, _ => setting.Value = !setting.Value));
            entries.Add(Describe());
        }

        /// <summary>
        /// Où annoncer les orientations. Trois positions, pas deux.
        ///
        /// « Chêne, nord-est, douze cases » : la direction est indispensable quand on cherche où
        /// aller, et c'est du bruit pur quand on veut seulement savoir ce qu'il y a sous ses pieds.
        /// Un simple oui/non aurait obligé à choisir entre bruit permanent et désorientation ;
        /// « scanner », le défaut, garde la direction là où viser est précisément le but.
        /// </summary>
        private static readonly string[] BearingModes = { "jamais", "scanner", "partout" };

        private static void AddBearingSetting(List<string> entries)
        {
            if (ModConfig.Bearings == null) return;

            string Value()
            {
                string mode = (ModConfig.Bearings.Value ?? "scanner").Trim().ToLowerInvariant();
                switch (mode)
                {
                    case "jamais": return Localization.Language.T("jamais", "never");
                    case "partout": return Localization.Language.T("partout", "everywhere");
                    default: return Localization.Language.T("scanner seulement", "scanner only");
                }
            }

            string Describe() => Localization.Language.Pair(
                Localization.Language.T("Annoncer les orientations", "Announce directions"), Value());

            void Cycle(int direction)
            {
                int index = Array.IndexOf(BearingModes, (ModConfig.Bearings.Value ?? "scanner").Trim().ToLowerInvariant());
                if (index < 0) index = 1;
                index = ((index + direction) % BearingModes.Length + BearingModes.Length) % BearingModes.Length;
                ModConfig.Bearings.Value = BearingModes[index];
            }

            _modSettings.Add((Describe, Cycle));
            entries.Add(Describe());
        }

        private static string OnOff(bool value) =>
            Localization.Language.T(value ? "activé" : "désactivé", value ? "on" : "off");

        /// <summary>
        /// La langue des annonces, en tête de liste.
        ///
        /// Elle y a sa place plus que tout autre réglage : c'est le seul dont un joueur peut avoir
        /// besoin sans comprendre un mot de ce que le mod lui dit. La laisser dans le fichier de
        /// configuration reviendrait à demander d'éditer un fichier à l'aveugle, dans une langue
        /// qu'on ne lit pas, pour pouvoir enfin comprendre le mod.
        ///
        /// Trois valeurs : suivre le jeu, forcer le français, forcer l'anglais.
        /// </summary>
        private static void AddLanguageSetting(List<string> entries)
        {
            var setting = ModConfig.SpeechLanguage;
            if (setting == null) return;

            string[] values = { "", "fr", "en" };

            string ValueName(string code) =>
                code == "fr" ? "Français"
                : code == "en" ? "English"
                : Localization.Language.T("comme le jeu", "same as the game");

            string Describe() => Localization.Language.Pair(
                Localization.Language.T("Langue des annonces", "Announcement language"),
                ValueName(setting.Value ?? ""));

            void Cycle(int direction)
            {
                int index = System.Array.IndexOf(values, setting.Value ?? "");
                if (index < 0) index = 0;
                index = ((index + direction) % values.Length + values.Length) % values.Length;
                setting.Value = values[index]; // met aussi Language.Override à jour, voir ModConfig
            }

            _modSettings.Add((Describe, Cycle));
            entries.Add(Describe());
        }

        // ------------------------------------------------------------------ Réglages du jeu

        /// <summary>
        /// Les contrôles réglables actuellement à l'écran. On ne retient que ce qui a une VALEUR —
        /// case à cocher, curseur, liste déroulante — et non les boutons, qui déclenchent une
        /// action plutôt que de porter un état, et qui restent atteignables par la navigation
        /// ordinaire.
        /// </summary>
        private static IEnumerable<Selectable> GameControls(Transform panel)
        {
            try
            {
                // Le panneau entier, lignes défilées hors champ comprises ; hors du menu de la
                // partie (options du menu principal), ce qui est à l'écran.
                IEnumerable<Selectable> candidates = panel != null
                    ? panel.GetComponentsInChildren<Selectable>(false)
                    : (IEnumerable<Selectable>)MenuNavigator.VisibleSelectables();
                return candidates.Where(s => s is Toggle || s is Slider || s is TMP_Dropdown || s is Dropdown);
            }
            catch { return Enumerable.Empty<Selectable>(); }
        }

        /// <summary>
        /// L'étiquette d'un contrôle : son propre texte, sinon celui d'un frère.
        ///
        /// C'est exactement le problème que l'affichage pose — l'étiquette est POSÉE à côté du
        /// contrôle, pas dedans. On réutilise l'extracteur du mod, déjà chargé de retrouver le
        /// libellé d'un élément qui n'en porte pas lui-même.
        /// </summary>
        private static string LabelOf(Selectable control)
        {
            try
            {
                // Chaque ligne du jeu pose son intitulé dans « DescriptionTMP », au-dessus du
                // contrôle. Sans ce lien on lisait le nom de l'objet : « Bosses Basculer ».
                Transform node = control.transform;
                for (int up = 0; up < 3 && node.parent != null; up++)
                {
                    node = node.parent;
                    var description = node.Find("DescriptionTMP")?.GetComponent<TMP_Text>();
                    if (description != null) return TextUtil.Clean(description.text);
                }

                string text = UiTextExtractor.ExtractAll(control.gameObject);
                text = TextUtil.Clean(text);
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            catch { return null; }
        }

        private static string Describe(string label, Selectable control)
        {
            switch (control)
            {
                case Toggle toggle:
                    return Localization.Language.Pair(label, Localization.Language.T(
                        toggle.isOn ? "coché" : "décoché", toggle.isOn ? "ticked" : "unticked"));
                case Slider slider:
                    // Quand le jeu écrit la valeur sur le curseur (« 20 min »), c'est elle qui parle.
                    string shown = TextUtil.Clean(slider.GetComponentInChildren<TMP_Text>()?.text);
                    if (!string.IsNullOrWhiteSpace(shown)) return Localization.Language.Pair(label, shown);
                    return Localization.Language.Pair(label, Localization.Language.T(
                        $"{Percent(slider)} pour cent", $"{Percent(slider)} per cent"));
                case TMP_Dropdown dropdown:
                    return Localization.Language.Pair(label, OptionText(dropdown));
                case Dropdown legacy:
                    return Localization.Language.Pair(label, LegacyOptionText(legacy));
                default:
                    return label;
            }
        }

        /// <summary>
        /// Un curseur s'annonce en POUR CENT de sa course, pas en valeur brute : « 0,73 » ne dit
        /// rien, « 73 pour cent » situe immédiatement.
        /// </summary>
        private static int Percent(Slider slider)
        {
            float range = slider.maxValue - slider.minValue;
            if (range <= 0f) return 0;
            return Mathf.RoundToInt((slider.value - slider.minValue) / range * 100f);
        }

        private static string OptionText(TMP_Dropdown dropdown) =>
            dropdown.value >= 0 && dropdown.value < dropdown.options.Count
                ? TextUtil.Clean(dropdown.options[dropdown.value].text)
                : Localization.Language.T("inconnu", "unknown");

        private static string LegacyOptionText(Dropdown dropdown) =>
            dropdown.value >= 0 && dropdown.value < dropdown.options.Count
                ? TextUtil.Clean(dropdown.options[dropdown.value].text)
                : Localization.Language.T("inconnu", "unknown");

        // ------------------------------------------------------------------ Modification

        /// <summary>
        /// Change la valeur d'une ligne et renvoie son nouveau libellé, ou null si elle ne peut pas
        /// bouger — bout de course d'un curseur, dernière option d'une liste — pour que l'appelant
        /// le signale par le bip de bord.
        /// </summary>
        private static string Adjust(int index, int direction)
        {
            if (index < _modSettings.Count) return AdjustModSetting(index, direction);

            int controlIndex = index - _modSettings.Count;
            if (controlIndex < 0 || controlIndex >= _controls.Count) return null;

            Selectable control = _controls[controlIndex];
            if (control == null || !control.gameObject.activeInHierarchy) return null;

            string label = LabelOf(control) ?? Localization.Language.T("Réglage", "Setting");

            try
            {
                switch (control)
                {
                    case Toggle toggle:
                        // Une case n'a que deux états : les deux directions la basculent, plutôt
                        // que d'en réserver une à chaque sens et de laisser l'autre sans effet.
                        toggle.isOn = !toggle.isOn;
                        return Describe(label, toggle);

                    case Slider slider:
                    {
                        float step = slider.wholeNumbers ? 1f : (slider.maxValue - slider.minValue) / 20f;
                        float wanted = Mathf.Clamp(slider.value + step * direction, slider.minValue, slider.maxValue);
                        if (Mathf.Approximately(wanted, slider.value)) return null;
                        slider.value = wanted;
                        return Describe(label, slider);
                    }

                    case TMP_Dropdown dropdown:
                    {
                        int wanted = dropdown.value + direction;
                        if (wanted < 0 || wanted >= dropdown.options.Count) return null;
                        dropdown.value = wanted;

                        // Changer la langue ouvre une fenêtre de confirmation et ferme le menu :
                        // sans la relayer, on restait devant une fenêtre muette.
                        var confirm = dropdown.GetComponent<Wish.ConfirmLangaugeChange>();
                        if (confirm != null)
                        {
                            AskLanguage(confirm, dropdown.options[wanted].text);
                            return null;
                        }
                        return Describe(label, dropdown);
                    }

                    case Dropdown legacy:
                    {
                        int wanted = legacy.value + direction;
                        if (wanted < 0 || wanted >= legacy.options.Count) return null;
                        legacy.value = wanted;
                        return Describe(label, legacy);
                    }
                }
            }
            catch
            {
                TolkSpeech.Speak("Ce réglage n'a pas pu être modifié.", true);
            }

            return null;
        }

        /// <summary>La question du jeu avant de changer de langue, sous forme de liste.</summary>
        private static void AskLanguage(Wish.ConfirmLangaugeChange confirm, string language)
        {
            ListMenu.Close(announce: false);
            ListMenu.Open(
                Localization.Language.T($"Passer le jeu en {language} ?", $"Switch the game to {language}?"),
                new List<string>
                {
                    Localization.Language.T("Non, garder la langue actuelle", "No, keep the current language"),
                    Localization.Language.T("Oui, changer : la partie est enregistrée et vous revenez au menu principal",
                        "Yes, switch: the game is saved and you return to the main menu")
                },
                onActivate: choice =>
                {
                    if (confirm == null) return;
                    if (choice == 1) confirm.ConfirmLanguageChange();
                    else confirm.CloseUI();
                });
        }

        private static string AdjustModSetting(int index, int direction)
        {
            var setting = _modSettings[index];
            setting.Cycle(direction); // BepInEx enregistre le fichier de config tout seul
            return setting.Label();
        }
    }
}
