using QFSW.QC;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SunHavenAccess.Localization;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// Lecture des champs de saisie de texte. Sans ça, taper du texte se fait dans le SILENCE
    /// TOTAL — ce qui bloquait la création de personnage : impossible de savoir ce qu'on a tapé.
    ///
    /// Deux familles de champs coexistent dans le jeu : `TMPro.SunHavenInputField` (copie modifiée
    /// embarquée par le jeu : nom du personnage, recherche) et `TMP_InputField` (le tchat, les
    /// réglages de partie coopérative). Elles n'ont aucun ancêtre commun utile, d'où les deux
    /// chemins de <see cref="Focused"/>.
    ///
    /// Sondage à chaque tick plutôt qu'abonnement à `onValueChanged` : les champs sont créés et
    /// détruits selon l'écran, le sondage fonctionne quel que soit le moment d'apparition.
    /// </summary>
    public static class TextInputReader
    {
        private struct Field
        {
            public Component Component;
            public string Text;
            public Graphic Placeholder;
            public bool Hidden;
        }

        private static Component _lastField;
        private static string _lastText = "";

        /// <summary>
        /// Un champ de saisie capte-t-il actuellement le clavier ? Utilisé par HotkeyManager pour
        /// SUSPENDRE toutes les touches du mod pendant la frappe — sans ça, taper « p » déclencherait
        /// l'annonce de position. Le signal du jeu (`UIHandler.IsInputFieldFocused`) ne connaît que
        /// les anciens champs Unity : le tchat ouvert doit être testé à part.
        /// </summary>
        public static bool IsTyping()
        {
            if (Focused(out _)) return true;
            if (ChatOpen()) return true;
            try { return Wish.UIHandler.IsInputFieldFocused(); }
            catch { return false; }
        }

        private static bool ChatOpen()
        {
            try
            {
                QuantumConsole console = QuantumConsole.Instance;
                return console != null && console.IsActive;
            }
            catch { return false; }
        }

        private static bool _chatWasOpen;

        public static void Tick()
        {
            // Le tchat s'ouvre sur une touche que rien ne confirme à l'oreille.
            bool chat = ChatOpen();
            if (chat != _chatWasOpen)
            {
                _chatWasOpen = chat;
                TolkSpeech.Speak(chat
                    ? Language.T("Tchat ouvert. Entrée pour envoyer, Échap pour fermer.", "Chat open. Enter to send, Escape to close.")
                    : Language.T("Tchat fermé.", "Chat closed."), interrupt: false);
            }

            if (!Focused(out Field field))
            {
                _lastField = null;
                _lastText = "";
                return;
            }

            string current = field.Text;

            if (field.Component != _lastField)
            {
                // Prise de focus : on annonce à quoi sert le champ et ce qu'il contient déjà.
                _lastField = field.Component;
                _lastText = current;
                if (chat) return; // l'ouverture du tchat vient d'être dite

                FocusReader.SuppressNextAnnouncement();
                string content = string.IsNullOrEmpty(current)
                    ? Language.T("vide", "empty")
                    : field.Hidden ? Language.T("masqué", "hidden") : current;
                TolkSpeech.Speak(Language.Pair(Describe(field), content) + ".", interrupt: true);
                return;
            }

            if (current == _lastText) return;

            AnnounceDifference(field.Hidden, _lastText, current);
            _lastText = current;
        }

        /// <summary>
        /// Écho de frappe : on annonce ce qui a CHANGÉ, pas tout le champ. Relire la chaîne
        /// entière à chaque lettre rendrait la saisie d'un nom insupportable.
        /// </summary>
        private static void AnnounceDifference(bool hidden, string before, string after)
        {
            if (hidden)
            {
                // Champ masqué (mot de passe) : ne jamais prononcer le contenu à voix haute.
                TolkSpeech.Speak(after.Length > before.Length
                    ? Language.T("étoile", "star")
                    : Language.T("supprimé", "deleted"), interrupt: true);
                return;
            }

            if (after.Length > before.Length && after.StartsWith(before))
            {
                string added = after.Substring(before.Length);
                TolkSpeech.Speak(added == " " ? Language.T("espace", "space") : added, interrupt: true);
                return;
            }

            if (after.Length < before.Length && before.StartsWith(after))
            {
                string removed = before.Substring(after.Length);
                TolkSpeech.Speak(Language.T($"supprimé {removed}", $"deleted {removed}"), interrupt: true);
                return;
            }

            // Changement non trivial (collage, insertion au milieu, effacement total) : on relit
            // tout, c'est le seul moyen de rester juste.
            TolkSpeech.Speak(string.IsNullOrEmpty(after) ? Language.T("vide", "empty") : after, interrupt: true);
        }

        /// <summary>
        /// Le champ réellement en train de recevoir la frappe : on part de la sélection Unity (le
        /// jeu sélectionne le champ en l'activant) et on confirme avec `isFocused`.
        /// </summary>
        private static bool Focused(out Field field)
        {
            field = default;
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null || !selected.activeInHierarchy) return false;

            SunHavenInputField own = selected.GetComponentInParent<SunHavenInputField>();
            if (own != null && own.isFocused)
            {
                field = new Field
                {
                    Component = own,
                    Text = own.text ?? "",
                    Placeholder = own.placeholder,
                    Hidden = own.inputType.ToString().Contains("Password")
                };
                return true;
            }

            TMP_InputField standard = selected.GetComponentInParent<TMP_InputField>();
            if (standard != null && standard.isFocused)
            {
                field = new Field
                {
                    Component = standard,
                    Text = standard.text ?? "",
                    Placeholder = standard.placeholder,
                    Hidden = standard.inputType == TMP_InputField.InputType.Password
                };
                return true;
            }

            return false;
        }

        /// <summary>
        /// Libellé du champ. Le texte d'invite est ce qui décrit le mieux son rôle ; à défaut on
        /// reste générique plutôt que d'annoncer un nom technique d'objet Unity.
        /// </summary>
        private static string Describe(Field field)
        {
            string hint = field.Placeholder switch
            {
                TextMeshProUGUI tmp => TextUtil.Clean(tmp.text),
                Text legacy => TextUtil.Clean(legacy.text),
                _ => null
            };
            return string.IsNullOrWhiteSpace(hint) ? Language.T("Champ de saisie", "Text field") : hint;
        }
    }
}
