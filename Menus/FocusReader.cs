using UnityEngine;
using UnityEngine.EventSystems;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// Lecture générique des menus : Sun Haven pilote toute sa navigation clavier/manette via
    /// UnityEngine.EventSystems.EventSystem (comme les choix de dialogue, les slots
    /// d'inventaire, les boutons de boutique...). Plutôt que de patcher chaque menu un par un,
    /// on surveille le GameObject actuellement sélectionné et on lit tout son texte à chaque
    /// changement : ça couvre inventaire, artisanat, boutiques, options, choix de dialogue,
    /// etc. de façon uniforme.
    /// </summary>
    public static class FocusReader
    {
        private static GameObject _lastFocused;
        private static string _pendingPrefix;

        /// <summary>
        /// Contexte à annoncer AVANT le prochain élément sélectionné, en une seule phrase
        /// ("Équipement, emplacement d'armure, chapeau, vide"). Utilisé par ZoneNavigator quand on
        /// change de zone : sans ça, il faudrait deux annonces concurrentes (le nom de la zone
        /// puis l'élément), dont la seconde couperait la première, puisque toute annonce de
        /// sélection interrompt la précédente.
        /// </summary>
        public static void SetPendingPrefix(string prefix) => _pendingPrefix = prefix;

        /// <summary>
        /// Ignore l'annonce du changement de sélection qui est en train de se faire. Utilisé quand
        /// un autre système du mod annonce déjà mieux ce même élément : typiquement la sélection
        /// d'une icône d'objet, dont TooltipReader lit le nom, la description ET la quantité.
        ///
        /// Ne vaut que pour l'image en cours et la suivante : si la sélection ne change finalement
        /// pas, le silence demandé ne doit pas avaler le prochain déplacement du joueur.
        /// </summary>
        public static void SuppressNextAnnouncement() => _suppressUntilFrame = Time.frameCount + 1;

        private static int _suppressUntilFrame = -1;

        private static float _mutedUntil;

        /// <summary>
        /// Se tait un court instant : une action (prendre, poser, transférer) vient d'être lancée
        /// et sera racontée en une seule phrase, que les changements de sélection qu'elle
        /// provoque ne doivent pas couper.
        /// </summary>
        public static void Mute(float seconds) => _mutedUntil = Time.unscaledTime + seconds;

        public static void Tick()
        {
            EventSystem es = EventSystem.current;
            if (es == null) return;

            GameObject current = es.currentSelectedGameObject;

            // Une liste vocale ouverte par-dessus un menu du jeu est la SEULE chose qui doit
            // parler. Rendre les flèches inertes pour le jeu ne suffit pas : Sun Haven lit le
            // clavier par Rewired, indépendamment du système d'évènements d'Unity, donc sa
            // sélection peut continuer de bouger sous la liste. On annonçait alors les deux à la
            // fois, chacun coupant l'autre — ce qui donnait l'impression que la liste ne changeait
            // rien. On suit la sélection sans rien en dire, pour ne pas annoncer un déplacement
            // périmé au moment où la liste se referme.
            if (VoiceMenus.AnyOpen || Time.unscaledTime < _mutedUntil)
            {
                _lastFocused = current;
                _pendingPrefix = null;
                return;
            }

            if (current == _lastFocused) return;
            _lastFocused = current;

            string prefix = _pendingPrefix;
            _pendingPrefix = null;

            if (Time.frameCount <= _suppressUntilFrame)
            {
                _suppressUntilFrame = -1;
                // Le nom de la zone ne doit pas se perdre : c'est l'infobulle qui le dira.
                if (!string.IsNullOrWhiteSpace(prefix)) TooltipReader.SetPendingPrefix(prefix);
                return;
            }

            if (current == null || !current.activeInHierarchy) return;

            string text = UiTextExtractor.ExtractAll(current);
            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(prefix)) return;

            string spoken = string.IsNullOrWhiteSpace(prefix) ? text : $"{prefix}, {text}";
            TolkSpeech.Speak(spoken, interrupt: true);
        }
    }
}
