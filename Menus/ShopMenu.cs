using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Wish;
using SunHavenAccess.Info;
using SunHavenAccess.Patches;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// La boutique : parcourir, connaître le prix, et savoir ce que ça coûtera VRAIMENT.
    ///
    /// CE QUI MARCHAIT DÉJÀ, ET CE QUI MANQUAIT. L'écran de boutique se parcourait correctement —
    /// c'est ce qui a été dit en jeu. Ce qui manquait, c'est le calcul : le prix affiché est celui
    /// de l'unité, et les boutons du jeu achètent par un, cinq ou vingt. Combien coûtent vingt
    /// graines ? Peut-on se les payer ? À l'œil, on lit le prix, on regarde sa bourse, on tranche
    /// en une seconde. Sans la vue, il faudrait multiplier de tête à chaque article.
    ///
    /// CE QU'ON FAIT. Chaque article s'annonce avec son prix unitaire et son stock. Le valider
    /// ouvre les quantités — et CHAQUE quantité annonce son prix TOTAL avant qu'on la choisisse,
    /// pas après. Acheter n'est jamais une découverte.
    ///
    /// CE QU'ON DIT SANS QU'ON DEMANDE. Ce qu'on possède, et donc combien on peut s'offrir. C'est
    /// la question qu'on se pose devant chaque article, et la seule dont la réponse ne soit écrite
    /// nulle part à portée d'oreille.
    ///
    /// AUCUN SONDAGE : `ShopUI.OpenUI` et `CloseUI` préviennent aux deux instants qui comptent.
    /// </summary>
    internal static class ShopMenu
    {
        private const string OwnerTag = "boutique";

        /// <summary>Instant limite d'attente des articles ; zéro quand on n'attend rien.</summary>
        private static float _waitUntil;
        private static float _nextPoll;
        private static int _lastCount;

        [HarmonyPatch(typeof(ShopUI), nameof(ShopUI.OpenUI))]
        public static class OpenPatch
        {
            private static void Postfix(ShopUI __instance) =>
                PatchGuard.Run("BoutiqueOuverte", () =>
                {
                    _openUi = __instance;
                    _lastCount = 0;
                    _waitUntil = Time.unscaledTime + 4f;
                });
        }

        [HarmonyPatch(typeof(ShopUI), nameof(ShopUI.CloseUI))]
        public static class ClosePatch
        {
            private static void Postfix(ShopUI __instance) =>
                PatchGuard.Run("BoutiqueFermee", () =>
                {
                    _waitUntil = 0f;
                    ListMenu.CloseIfOwner(OwnerTag, false);
                });
        }

        internal static void Tick()
        {
            if (_waitUntil == 0f) return; // rien en attente : coût nul
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.1f;

            if (Time.unscaledTime > _waitUntil)
            {
                // ON RENONCE EN LE DISANT.
                //
                // L'établi a montré ce que coûte un abandon silencieux : la liste ne s'ouvrait pas,
                // et rien ne permettait de savoir si le mod n'avait pas vu l'écran ou s'il avait
                // cherché en vain. Une phrase, et le journal, valent mieux qu'un écran muet.
                //
                // Si cela se produit ici, la cause sera probablement la même : une liste virtuelle,
                // dont le jeu ne construit que les quelques articles réellement visibles. Il
                // faudra alors lire la boutique elle-même plutôt que son affichage.
                _waitUntil = 0f;
                List<BuyableItem> late = Items();
                if (late.Count > 0) { Open(late); return; } // mieux vaut une liste imparfaite que rien
                Plugin.Log?.LogInfo("Boutique : aucun article trouvé à l'écran.");
                TolkSpeech.Speak(Localization.Language.T(
                    "Aucun article lu dans cette boutique.", "No item read in this shop."), true);
                return;
            }

            List<BuyableItem> items = Items();
            if (items.Count == 0) return; // articles pas encore construits, on repasse

            // ATTENDRE QUE CHAQUE VIGNETTE SOIT REMPLIE. La boutique crée ses vignettes tout de suite
            // mais les remplit ensuite, une à une, à mesure que la base d'objets répond. Ouvrir la
            // liste entre les deux donnait douze entrées affichant toutes le texte par défaut du
            // modèle — « comme si c'était un seul item », signalé en jeu. Un objet encore vide a un
            // identifiant nul : on repasse tant qu'il en reste, dans la limite de l'attente.
            // Les articles arrivent un à un : on attend aussi que leur nombre ne bouge plus.
            bool growing = items.Count != _lastCount;
            _lastCount = items.Count;
            if (growing || items.Any(i => IdOf(i) == 0)) return;

            _waitUntil = 0f;
            Open(items);
        }

        private static System.Reflection.FieldInfo _panelField;

        /// <summary>L'écran qui vient de s'ouvrir : la boutique à lire est celle qui le porte.</summary>
        private static ShopUI _openUi;

        /// <summary>
        /// Les articles réellement en vente, lus DANS le panneau de la boutique.
        ///
        /// Un balayage global de la scène ne trouvait qu'UN `BuyableItem` : le MODÈLE de vignette
        /// que la boutique garde de côté pour en fabriquer des copies. La liste s'ouvrait donc avec
        /// une seule entrée, et chaque flèche butait sur un bord — d'où le bip signalé en jeu, et
        /// l'impression d'être coincé dans un menu vide.
        ///
        /// Les vraies vignettes sont rangées sous `_shopPanel`, et elles seules. Y aller
        /// directement écarte le modèle sans avoir à le reconnaître, et donne la liste complète
        /// dans l'ordre où la boutique la présente.
        /// </summary>
        private static List<BuyableItem> Items()
        {
            try
            {
                if (_openUi == null) return new List<BuyableItem>();

                _panelField ??= typeof(Shop).GetField("_shopPanel",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                // LE COMPTOIR DONT L'ÉTAGÈRE EST DANS CET ÉCRAN. À l'ouverture, le jeu sort
                // l'écran de boutique de sous son commerçant pour le poser sur l'interface :
                // « le parent de l'écran » ne menait donc à rien, et le repli prenait le premier
                // commerçant venu, dont les étagères ne sont jamais remplies — douze lignes
                // portant toutes le nom du modèle, signalé en jeu.
                foreach (Shop shop in Object.FindObjectsOfType<Shop>())
                {
                    if (_panelField?.GetValue(shop) is Transform panel && panel.IsChildOf(_openUi.transform))
                        return panel.GetComponentsInChildren<BuyableItem>(includeInactive: false)
                            .Where(b => b != null)
                            .ToList();
                }
                return new List<BuyableItem>();
            }
            catch { return new List<BuyableItem>(); }
        }

        private static void Open(List<BuyableItem> items)
        {
            // Le texte affiché par la vignette n'est fiable que s'il diffère d'une ligne à l'autre :
            // des vignettes recyclées gardent parfois le texte du modèle, identique partout — douze
            // entrées « mushroom » signalées en jeu. Dans ce cas, chaque nom vient de l'identifiant
            // de l'objet, qui, lui, est propre à la ligne.
            _distrustShown = items.Select(i => TextUtil.Clean(i.itemNameTMP?.text))
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .GroupBy(t => t).Any(g => g.Count() > 1);


            var entries = items.Select(Describe).ToList();

            // LA LISTE S'ANNONCE. Elle s'ouvrait en silence, pour ne pas parler par-dessus le
            // montant de la bourse. Résultat signalé en jeu : « j'ai rien, pas de liste ». Une
            // liste muette est indiscernable d'une liste absente — on n'a aucune raison d'essayer
            // les flèches sur quelque chose dont rien ne dit que ça existe.
            //
            // La bourse passe donc DANS le titre plutôt qu'avant lui : une seule phrase, qui dit à
            // la fois ce qu'on a et qu'il y a quelque chose à parcourir.
            Plugin.Log?.LogInfo($"Boutique : {items.Count} article(s) lu(s) à l'écran.");

            ListMenu.Open(
                Localization.Language.T($"Boutique. {Purse()}", $"Shop. {Purse()}"),
                entries,
                chosen =>
                {
                    if (chosen >= 0 && chosen < items.Count) OpenItem(items, items[chosen]);
                },
                owner: OwnerTag);
        }

        /// <summary>
        /// Un article en une phrase : son nom, son prix à l'unité, et son stock quand il est limité.
        /// Le stock ne se dit que s'il compte — « en stock illimité » à chaque ligne serait du bruit.
        /// </summary>
        private static string Describe(BuyableItem item)
        {
            string name = Name(item);
            string price = UnitPrice(item);

            string stock = item.Qty > 0
                ? Localization.Language.T($", {item.Qty} en stock", $", {item.Qty} in stock")
                : string.Empty;

            return string.IsNullOrEmpty(price) ? name + stock : $"{name}, {price}{stock}";
        }

        /// <summary>Vrai, pour la boutique ouverte, quand les textes des vignettes se répètent.</summary>
        private static bool _distrustShown;

        private static int IdOf(BuyableItem item)
        {
            try { return item.itemImage?.Item?.ID() ?? 0; }
            catch { return 0; }
        }

        private static string Name(BuyableItem item)
        {
            // LE NOM QUE LA BOUTIQUE A DÉJÀ TRADUIT PASSE EN PREMIER. Elle écrit
            // `UnformattedDisplayName` dans la vignette, c'est-à-dire le nom dans la langue du
            // joueur. Notre base d'identifiants, elle, ne rend le nom traduit qu'une fois chargé et
            // répond entre-temps par le nom interne anglais — d'où des articles en anglais.
            string shown = TextUtil.Clean(item.itemNameTMP?.text);
            if (!_distrustShown && !string.IsNullOrWhiteSpace(shown) && IdOf(item) != 0) return shown;

            try
            {
                string named = ItemNames.Get(IdOf(item));
                if (!string.IsNullOrWhiteSpace(named)) return named;
            }
            catch { }

            return string.IsNullOrWhiteSpace(shown) ? Localization.Language.T("Article", "Item") : shown;
        }

        /// <summary>
        /// Le prix unitaire, dans la monnaie réellement demandée. Une boutique peut vendre contre
        /// des pièces, des billets, des orbes ou un OBJET, et annoncer « pièces » partout ferait
        /// croire qu'on peut payer avec ce qu'on n'a pas.
        /// </summary>
        private static string UnitPrice(BuyableItem item)
        {
            if (UnitCost(item) > 0) return $"{UnitCost(item)} {Currency(item)}";

            string text = TextUtil.Clean(item.priceTMP?.text);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        // Le jeu range le prix en objets dans `coinsPrice` quand une monnaie-objet est désignée.
        private static int UnitCost(BuyableItem item) =>
            item.itemToUseAsCurrency != null || item.coinsPrice > 0 ? item.coinsPrice
            : item.ticketsPrice > 0 ? item.ticketsPrice
            : item.orbsPrice;

        private static string Currency(BuyableItem item)
        {
            if (item.itemToUseAsCurrency != null) return ItemNames.Get(item.itemToUseAsCurrency.id);
            return item.coinsPrice > 0 ? Localization.Language.T("pièces", "coins")
                : item.ticketsPrice > 0 ? Localization.Language.T("billets", "tickets")
                : Localization.Language.T("orbes", "orbs");
        }

        /// <summary>Ce qu'on possède dans la monnaie de cet article.</summary>
        private static int Owned(BuyableItem item)
        {
            if (item.itemToUseAsCurrency != null)
                return Player.Instance.Inventory.GetAmount(item.itemToUseAsCurrency.id);
            return item.coinsPrice > 0 ? GameSave.Coins
                : item.ticketsPrice > 0 ? GameSave.Tickets
                : GameSave.Orbs;
        }

        private static string Purse()
        {
            try
            {
                int coins = GameSave.Coins;
                return Localization.Language.T($"Vous avez {coins} pièces.", $"You have {coins} coins.");
            }
            catch { return string.Empty; }
        }

        /// <summary>
        /// Les quantités, chacune avec SON PRIX TOTAL dans son intitulé.
        ///
        /// C'est tout l'objet de cet écran : « acheter 20 » ne dit rien, « acheter 20, 240 pièces »
        /// dit tout. Le calcul se fait avant le choix, jamais après — on ne découvre pas le prix
        /// d'un achat une fois qu'il est fait.
        /// </summary>
        /// <summary>
        /// ACHETER N'EST PAS PARTIR. Même raison qu'à l'établi : on prend cinq graines, puis cinq
        /// autres, puis on regarde ce que la bourse permet encore. Refermer la fiche à chaque achat
        /// obligerait à rouvrir la boutique entre deux lots.
        /// </summary>
        private static void OpenItem(List<BuyableItem> all, BuyableItem item) =>
            OpenItem(all, item, announce: true);

        private static void Reopen(List<BuyableItem> all, BuyableItem item) =>
            OpenItem(all, item, announce: false);

        private static void OpenItem(List<BuyableItem> all, BuyableItem item, bool announce)
        {
            string name = Name(item);
            int unit = UnitCost(item);
            string currency = Currency(item);

            string Line(string label, int amount) =>
                unit > 0
                    ? Localization.Language.T($"{label}, {unit * amount} {currency}", $"{label}, {unit * amount} {currency}")
                    : label;

            var actions = new List<string>
            {
                Line(Localization.Language.T("Acheter 1", "Buy 1"), 1),
                Line(Localization.Language.T("Acheter 5", "Buy 5"), 5),
                Line(Localization.Language.T("Acheter 20", "Buy 20"), 20),
                Localization.Language.T("Acheter une autre quantité", "Buy another amount"),
                Localization.Language.T("Ce que je peux m'offrir", "What I can afford"),
            };

            ListMenu.Open(name, actions,
                chosen =>
                {
                    switch (chosen)
                    {
                        case 0: Buy(item, 1, name); break;
                        case 1: Buy(item, 5, name); break;
                        case 2: Buy(item, 20, name); break;

                        // La saisie remet la fiche elle-même : la rouvrir ici la refermerait
                        // aussitôt sous la saisie.
                        case 3: AskAmount(all, item, name); return;

                        default:
                            TolkSpeech.Speak(Affordable(item, name), true);
                            break;
                    }
                },
                onExitUp: () => Open(all),
                owner: OwnerTag,
                announce: announce,
                keepOpen: i => i != 3);
        }

        private static string Affordable(BuyableItem item, string name)
        {
            int unit = UnitCost(item);
            if (unit <= 0) return Localization.Language.T("Prix inconnu.", "Price unknown.");

            try
            {
                int owned = Owned(item);
                string currency = Currency(item);
                return Localization.Language.T(
                    $"{unit} {currency} l'unité. Vous en avez {owned}, de quoi prendre {owned / unit} fois cet article.",
                    $"{unit} {currency} each. You have {owned}, enough for {owned / unit} of this item.");
            }
            catch { return Localization.Language.T("Prix inconnu.", "Price unknown."); }
        }

        private static void AskAmount(List<BuyableItem> all, BuyableItem item, string name)
        {
            TextPrompt.Ask(
                Localization.Language.T($"Combien de {name} ?", $"How many {name}?"),
                null,
                typed =>
                {
                    // Quoi qu'il advienne — nombre valide, faute de frappe, refus — on revient à la
                    // fiche. Se retrouver hors de la boutique après une faute serait doublement puni.
                    if (!int.TryParse(typed.Trim(), out int amount) || amount <= 0)
                    {
                        TolkSpeech.Speak(Localization.Language.T(
                            "Ce n'est pas un nombre.", "That is not a number."), true);
                        Reopen(all, item);
                        return;
                    }

                    if (amount > 200)
                    {
                        TolkSpeech.Speak(Localization.Language.T(
                            "Deux cents au maximum.", "Two hundred at most."), true);
                        Reopen(all, item);
                        return;
                    }

                    Buy(item, amount, name);
                    Reopen(all, item);
                });
        }

        /// <summary>
        /// Achète en cliquant, autant de fois que demandé. On passe par le bouton du jeu plutôt que
        /// par sa logique interne : c'est exactement ce que ferait quelqu'un qui voit, donc toutes
        /// ses vérifications — l'argent, le stock, la place dans le sac — s'appliquent sans qu'on
        /// ait à les refaire ni à risquer de les contredire.
        /// </summary>
        private static void Buy(BuyableItem item, int amount, string name)
        {
            int unit = UnitCost(item);
            int done = 0;

            try
            {
                for (int i = 0; i < amount; i++)
                {
                    if (item == null || item.buyButton == null || !item.buyButton.interactable) break;
                    // Le bouton ne se grise qu'à l'image suivante, et la boutique ignore en silence un
                    // achat trop cher : sans ce test on annonçait des achats qui n'avaient pas eu lieu.
                    if (unit > 0 && Owned(item) < unit) break;
                    item.buyButton.onClick.Invoke();
                    done++;
                }
            }
            catch { }

            if (done == 0)
            {
                TolkSpeech.Speak(Localization.Language.T(
                    $"Impossible d'acheter {name} : argent, stock ou place insuffisants.",
                    $"Cannot buy {name}: not enough money, stock or space."), true);
                return;
            }

            string total = unit > 0
                ? Localization.Language.T($" pour {unit * done} {Currency(item)}", $" for {unit * done} {Currency(item)}")
                : string.Empty;

            // On dit ce qui a RÉELLEMENT été acheté, pas ce qui était demandé : la boutique s'arrête
            // dès qu'une condition manque, et annoncer vingt quand cinq sont passés serait un
            // mensonge qu'on ne découvrirait qu'en comptant son sac.
            TolkSpeech.Speak(done == amount
                ? Localization.Language.T($"Acheté : {done} × {name}{total}. {Purse()}",
                                          $"Bought: {done} × {name}{total}. {Purse()}")
                : Localization.Language.T($"{done} {name} sur {amount}{total} : la boutique s'est arrêtée là. {Purse()}",
                                          $"{done} {name} out of {amount}{total}: the shop stopped there. {Purse()}"), true);
        }
    }
}
