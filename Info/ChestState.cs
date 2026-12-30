using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Wish;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// Ce qu'il faut savoir d'un coffre ouvert, réuni en un seul endroit.
    ///
    /// LE PIÈGE QUE CECI ÉVITE. Ouvrir un coffre ne montre pas VOTRE inventaire : le jeu en fabrique
    /// une copie (`Chest.playerInventory`), et c'est elle qu'on manipule à l'écran. À la fermeture,
    /// cette copie est écrite par-dessus `Player.Inventory`. Tout ce qu'on modifie dans
    /// `Player.Instance.Inventory` pendant qu'un coffre est ouvert est donc perdu — ou, pire,
    /// DUPLIQUÉ quand l'objet a entre-temps rejoint le coffre. Toute action sur le sac doit passer
    /// par <see cref="Bag"/>.
    /// </summary>
    internal static class ChestState
    {
        /// <summary>Un coffre est-il ouvert devant le joueur ?</summary>
        internal static bool IsOpen => ItemIcon.ExternalInventory != null && ItemIcon.PrimaryInventory != null;

        /// <summary>Le contenu du coffre ouvert, ou null.</summary>
        internal static Inventory Contents => IsOpen ? ItemIcon.ExternalInventory : null;

        /// <summary>Le sac à dos à lire et à modifier MAINTENANT (voir ci-dessus).</summary>
        internal static Inventory Bag
        {
            get
            {
                if (IsOpen) return ItemIcon.PrimaryInventory;
                Player player = Player.Instance;
                return player != null ? player.Inventory : null;
            }
        }

        private static FieldInfo _dataField;

        /// <summary>
        /// Le coffre est-il ouvert par quelqu'un (un autre joueur en coopération) ? Écrire dedans
        /// serait écrasé quand il le referme.
        /// </summary>
        internal static bool InUse(Chest chest) => Data(chest)?.inUse ?? false;

        /// <summary>Le nom que le joueur a donné au coffre, ou null.</summary>
        internal static string Name(Chest chest) => Data(chest)?.name;

        private static ChestData Data(Chest chest)
        {
            if (chest == null) return null;
            try
            {
                _dataField ??= typeof(Chest).GetField("data", BindingFlags.NonPublic | BindingFlags.Instance);
                return _dataField?.GetValue(chest) as ChestData;
            }
            catch { return null; }
        }

        /// <summary>
        /// Les piles d'un inventaire entre deux emplacements (bornes incluses), regroupées par nom,
        /// la plus fournie en tête. <paramref name="stacks"/> reçoit le nombre d'emplacements occupés.
        /// </summary>
        internal static List<KeyValuePair<string, int>> Totals(Inventory inventory, int first, int last, out int stacks)
        {
            stacks = 0;
            var totals = new Dictionary<string, int>();
            if (inventory?.Items == null) return new List<KeyValuePair<string, int>>();

            for (int i = first; i <= last && i < inventory.Items.Count; i++)
            {
                SlotItemData slot = inventory.Items[i];
                if (slot?.item == null || slot.amount <= 0) continue;

                int id = slot.item.ID();
                if (id <= 0) continue;

                string name = TextUtil.Clean(ItemNames.Get(id));
                if (string.IsNullOrWhiteSpace(name)) name = Localization.Language.T("objet inconnu", "unknown item");

                stacks++;
                totals.TryGetValue(name, out int already);
                totals[name] = already + slot.amount;
            }

            return totals.OrderByDescending(kv => kv.Value).ToList();
        }

        /// <summary>« 12 Bois, 3 Pierre », avec « et N autres » au-delà de <paramref name="max"/>.</summary>
        internal static string Describe(List<KeyValuePair<string, int>> totals, int max = int.MaxValue)
        {
            string list = string.Join(", ", totals.Take(max).Select(kv => $"{kv.Value} {kv.Key}"));
            int rest = totals.Count - max;
            if (rest > 0)
                list += Localization.Language.T($", et {rest} autre{(rest > 1 ? "s" : "")}", $", and {rest} more");
            return list;
        }

        /// <summary>Emplacements d'un coffre, et combien sont libres.</summary>
        internal static int FreeSlots(Inventory inventory)
        {
            if (inventory?.Items == null) return 0;
            int free = 0;
            for (int i = 0; i < inventory.maxSlots && i < inventory.Items.Count; i++)
            {
                SlotItemData slot = inventory.Items[i];
                if (slot?.item == null || slot.item.ID() <= 0) free++;
            }
            return free;
        }
    }
}
