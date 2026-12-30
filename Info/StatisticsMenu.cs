using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using SunHavenAccess.Menus;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// L'onglet Statistiques en liste.
    ///
    /// Le panneau range chaque statistique dans un bloc portant son intitulé (`StatNameTMP`) et
    /// sa valeur (`StatAmountTMP`), sous quatre titres. On les lit par ce lien, et non par leur
    /// position : réunir les textes de même hauteur mélangeait les deux colonnes et ramassait en
    /// plus tout l'affichage de la partie derrière le menu.
    ///
    /// Un sous-onglet sans ce découpage (Nourriture) retombe sur la lecture ligne à ligne, limitée
    /// au panneau.
    /// </summary>
    public static class StatisticsMenu
    {
        /// <summary>
        /// Écart de hauteur en deçà duquel deux textes sont considérés sur la même ligne. Exprimé
        /// en fraction de la hauteur totale occupée par le panneau, jamais en pixels : une valeur
        /// absolue dépendrait de la résolution et du facteur d'échelle de l'interface.
        /// </summary>
        private const float SameRowFraction = 0.02f;

        public static void Open()
        {
            Transform panel = MajorPanel.Named("Stats");
            List<TMPro.TextMeshProUGUI> texts = panel == null
                ? new List<TMPro.TextMeshProUGUI>()
                : panel.GetComponentsInChildren<TMPro.TextMeshProUGUI>(false)
                    .Where(t => !string.IsNullOrWhiteSpace(t.text)
                                && t.name != "StatsTitleTMP"
                                && t.GetComponentInParent<UnityEngine.UI.Button>() == null)
                    .ToList();
            if (texts.Count == 0)
            {
                TolkSpeech.Speak("Aucune statistique à afficher.", true);
                return;
            }

            List<string> paired = Paired(texts);
            ListMenu.Open("Statistiques", paired.Count > 0 ? paired : BuildRows(texts));
        }

        /// <summary>« PV : 30 », précédées du titre de leur rubrique, dans l'ordre du panneau.</summary>
        private static List<string> Paired(List<TMPro.TextMeshProUGUI> texts)
        {
            var rows = new List<string>();
            foreach (TMPro.TextMeshProUGUI text in texts)
            {
                if (text.name == "TitleTMP")
                {
                    rows.Add(TextUtil.Clean(text.text));
                }
                else if (text.name == "StatNameTMP")
                {
                    var amount = text.transform.parent.Find("StatAmountTMP")?.GetComponent<TMPro.TextMeshProUGUI>();
                    rows.Add(Localization.Language.Pair(TextUtil.Clean(text.text), TextUtil.Clean(amount?.text)));
                }
            }
            return rows.Any(r => r != null) && texts.Any(t => t.name == "StatNameTMP")
                ? rows.Where(r => !string.IsNullOrWhiteSpace(r)).ToList()
                : new List<string>();
        }

        /// <summary>
        /// Regroupe les textes par ligne, de haut en bas, chaque ligne lue de gauche à droite.
        /// Un intitulé et sa valeur se retrouvent ainsi dans la même entrée — « Récoltes : 142 »
        /// plutôt que deux entrées séparées dont la seconde ne voudrait rien dire.
        /// </summary>
        private static List<string> BuildRows(List<TMPro.TextMeshProUGUI> texts)
        {
            var sorted = texts.OrderByDescending(t => t.transform.position.y).ToList();

            float top = sorted[0].transform.position.y;
            float bottom = sorted[sorted.Count - 1].transform.position.y;
            float tolerance = Mathf.Max((top - bottom) * SameRowFraction, 0.01f);

            var rows = new List<string>();
            var current = new List<TMPro.TextMeshProUGUI> { sorted[0] };

            for (int i = 1; i < sorted.Count; i++)
            {
                bool sameRow = Mathf.Abs(sorted[i].transform.position.y - current[0].transform.position.y) <= tolerance;
                if (!sameRow)
                {
                    rows.Add(Join(current));
                    current = new List<TMPro.TextMeshProUGUI>();
                }
                current.Add(sorted[i]);
            }
            rows.Add(Join(current));

            return rows.Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
        }

        private static string Join(List<TMPro.TextMeshProUGUI> row) =>
            string.Join(Localization.Language.T(" : ", ": "), row
                .OrderBy(t => t.transform.position.x)
                .Select(t => TextUtil.Clean(t.text))
                .Where(s => !string.IsNullOrWhiteSpace(s)));
    }
}
