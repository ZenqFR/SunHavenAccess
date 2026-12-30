using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wish;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// Actions de confort sur l'inventaire : trier, résumer le contenu, ranger dans les coffres.
    /// Sans elles, la seule façon de savoir ce qu'on possède est de parcourir les 40 emplacements
    /// un par un — ce qui reste lisible, mais très lent.
    ///
    /// Toutes passent par <see cref="ChestState.Bag"/> : quand un coffre est ouvert, c'est la copie
    /// du sac affichée par le coffre qu'il faut lire et modifier, jamais `Player.Inventory`.
    /// </summary>
    public static class InventoryActions
    {
        /// <summary>
        /// Rayon de rangement, en unités de monde (≈ cases). Volontairement court : le joueur ne
        /// voit pas où partent ses objets, un rangement à distance serait impossible à retrouver.
        /// </summary>
        private const float ChestRadius = 12f;

        /// <summary>Le sac à dos : emplacements 10 à 49. 0-9 = barre d'action, 50+ = équipement.</summary>
        private const int BagFirst = 10;
        private const int BagLast = 49;

        // ------------------------------------------------------------------ Tri

        /// <summary>
        /// Trie le coffre quand on est dedans, sinon le sac à dos seul : réorganiser la barre
        /// d'action ou l'équipement dans le dos du joueur serait déroutant.
        /// </summary>
        public static void SortBackpack()
        {
            Inventory bag = Bag();
            if (bag == null) return;

            ItemActions.KeepPlace();

            if (ChestState.IsOpen &&Menus.ZoneNavigator.CurrentZone() == Menus.ZoneNavigator.Zone.Chest)
            {
                Inventory chest = ChestState.Contents;
                chest.Sort();
                chest.UpdateInventory();
                TolkSpeech.Speak(Localization.Language.T("Coffre trié.", "Chest sorted."), true);
                return;
            }

            bag.SortPlayerInventory();
            bag.UpdateInventory();
            TolkSpeech.Speak(Localization.Language.T("Sac à dos trié.", "Backpack sorted."), true);
        }

        // -------------------------------------------------------------- Résumé

        /// <summary>
        /// Annonce le contenu regroupé par objet. Lit les DONNÉES de l'inventaire et non les icônes
        /// à l'écran : la touche répond donc aussi inventaire fermé, en pleine partie.
        /// </summary>
        public static void AnnounceContents()
        {
            Inventory bag = Bag();
            if (bag == null) return;

            var bagTotals = ChestState.Totals(bag, BagFirst, BagLast, out int bagStacks);
            int bagSize = Mathf.Max(0, Mathf.Min(bag.maxSlots, BagLast + 1) - BagFirst);
            int bagFree = Mathf.Max(0, bagSize - bagStacks);

            // Coffre ouvert : on parle de lui, sauf si l'on est en train de parcourir son sac.
            Menus.ZoneNavigator.Zone zone = Menus.ZoneNavigator.CurrentZone();
            if (ChestState.IsOpen && zone != Menus.ZoneNavigator.Zone.Backpack
                && zone != Menus.ZoneNavigator.Zone.ActionBar)
            {
                Inventory chest = ChestState.Contents;
                var totals = ChestState.Totals(chest, 0, chest.Items.Count - 1, out _);
                int free = ChestState.FreeSlots(chest);
                TolkSpeech.Speak(totals.Count == 0
                    ? Localization.Language.T($"Coffre vide, {free} emplacements.", $"Chest empty, {free} slots.")
                    : Localization.Language.T(
                        $"Coffre : {ChestState.Describe(totals)}. {free} emplacements libres.",
                        $"Chest: {ChestState.Describe(totals)}. {free} free slots."), true);
                return;
            }

            if (bagTotals.Count == 0)
            {
                TolkSpeech.Speak(Localization.Language.T("Sac à dos vide.", "Backpack empty."), true);
                return;
            }

            // Du plus abondant au moins abondant : ce qu'on cherche en priorité est en général
            // ce dont on a beaucoup (ressources), et ça évite de finir par les objets uniques.
            TolkSpeech.Speak(Localization.Language.T(
                $"Sac à dos : {ChestState.Describe(bagTotals)}. {bagFree} emplacements libres.",
                $"Backpack: {ChestState.Describe(bagTotals)}. {bagFree} free slots."), true);
        }

        // ------------------------------------------------------------ Rangement

        /// <summary>
        /// Dépose tout ce dont un coffre contient déjà un exemplaire : dans le coffre ouvert s'il y
        /// en a un, sinon dans les coffres proches. Seul le SAC est vidé, jamais la barre d'action :
        /// la méthode du jeu (`TransferSimilarToOtherInventory`) emporte aussi les outils et les
        /// graines en main, et `TransferToNearbyChests` vise tous les coffres chargés, quelle que
        /// soit la distance.
        /// </summary>
        public static void StoreInNearbyChests()
        {
            Inventory bag = Bag();
            Player player = Player.Instance;
            if (bag == null || player == null) return;

            var moved = new Dictionary<string, int>();
            int chestsFilled = 0;

            ItemActions.KeepPlace();

            if (ChestState.IsOpen)
            {
                if (Transfer(bag, ChestState.Contents, moved)) chestsFilled = 1;
                ChestState.Contents.UpdateInventory();
            }
            else
            {
                List<(Inventory Inventory, Chest Chest)> nearby = NearbyStorage(player.transform.position);
                if (nearby.Count == 0)
                {
                    TolkSpeech.Speak(Localization.Language.T("Aucun coffre à proximité.", "No chest nearby."), true);
                    return;
                }

                foreach ((Inventory inventory, Chest chest) in nearby)
                {
                    if (!Transfer(bag, inventory, moved)) continue;
                    chestsFilled++;

                    // Comme le fait le jeu : prévenir les autres joueurs du coffre modifié.
                    try { chest.UpdateChestForMultiplayer(); } catch { }
                }
            }

            if (chestsFilled == 0)
            {
                TolkSpeech.Speak(Localization.Language.T(
                    "Rien à ranger : aucun objet du sac n'est déjà dans un coffre, ou il n'y a plus de place.",
                    "Nothing to store: no backpack item is already in a chest, or there is no room left."), true);
                return;
            }

            bag.UpdateInventory();
            string list = ChestState.Describe(moved.OrderByDescending(kv => kv.Value).ToList(), 6);
            TolkSpeech.Speak(ChestState.IsOpen
                ? Localization.Language.T($"Rangé dans ce coffre : {list}.", $"Stored in this chest: {list}.")
                : Localization.Language.T(
                    $"Rangé dans {chestsFilled} coffre{(chestsFilled > 1 ? "s" : "")} : {list}.",
                    $"Stored in {chestsFilled} chest{(chestsFilled > 1 ? "s" : "")}: {list}."), true);
        }

        /// <summary>
        /// Les coffres de rangement à portée, le plus proche d'abord. Les machines qui héritent de
        /// `Chest` (trémie, mangeoire, collecteur) sont écartées, tout comme un coffre qu'un autre
        /// joueur tient ouvert : ce qu'on y mettrait serait effacé à sa fermeture.
        /// </summary>
        private static List<(Inventory, Chest)> NearbyStorage(Vector3 from)
        {
            return ChestManager.associatedChests
                .Where(pair => pair.Key != null && pair.Value != null && pair.Value.gameObject.activeInHierarchy)
                .Where(pair => pair.Value is not Hopper && pair.Value is not AnimalFeeder
                               && pair.Value is not AutoCollector && pair.Value is not HungryMonster)
                .Where(pair => !ChestState.InUse(pair.Value))
                .Select(pair => (Inventory: pair.Key, Chest: pair.Value,
                                 Distance: Vector3.Distance(pair.Value.transform.position, from)))
                .Where(c => c.Distance <= ChestRadius)
                .OrderBy(c => c.Distance)
                .Select(c => (c.Inventory, c.Chest))
                .ToList();
        }

        /// <summary>Déplace du sac vers ce coffre ce qu'il contient déjà. Vrai si quelque chose a bougé.</summary>
        private static bool Transfer(Inventory bag, Inventory chest, Dictionary<string, int> moved)
        {
            if (chest?.Items == null) return false;

            bool any = false;
            for (int i = BagFirst; i <= BagLast && i < bag.Items.Count; i++)
            {
                SlotItemData slot = bag.Items[i];
                if (slot?.item == null || slot.amount <= 0 || slot.item.ID() <= 0) continue;
                if (!chest.Items.Any(c => c?.item != null && c.amount > 0 && c.item.Equals(slot.item))) continue;
                if (!chest.CanAcceptItem(slot.item, slot.amount, out int accepted) || accepted <= 0) continue;

                string name = TextUtil.Clean(ItemNames.Get(slot.item.ID()))
                              ?? Localization.Language.T("objet", "item");
                chest.AddItem(slot.item, accepted, 0, sendNotification: false);
                bag.RemoveItemAt(i, accepted);

                moved.TryGetValue(name, out int already);
                moved[name] = already + accepted;
                any = true;
            }
            return any;
        }

        // --------------------------------------------------------------- Commun

        private static Inventory Bag()
        {
            Inventory bag = ChestState.Bag;
            if (bag == null)
                TolkSpeech.Speak(Localization.Language.T("Le jeu n'est pas encore chargé.", "The game is not loaded yet."), true);
            return bag;
        }
    }
}
