using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Wish;

namespace SunHavenAccess.Menus
{
    /// <summary>
    /// Le panneau affiché dans le menu principal. Lire CE panneau, et non « tout le texte à
    /// l'écran » : l'affichage de la partie, les quêtes et le bilan de la veille restent derrière.
    /// </summary>
    internal static class MajorPanel
    {
        private static FieldInfo _panels;

        /// <summary>Le panneau ouvert s'il porte ce nom (« Stats », « Settings »), sinon null.</summary>
        internal static Transform Named(string name)
        {
            if (Player.Instance == null || !UIHandler.InventoryOpen) return null;
            PlayerInventory inventory = Player.Instance.PlayerInventory;
            if (inventory == null) return null;

            _panels ??= AccessTools.Field(typeof(PlayerInventory), "_panels");
            return (_panels?.GetValue(inventory) as List<Transform>)?
                .FirstOrDefault(p => p != null && p.name == name && p.gameObject.activeInHierarchy);
        }
    }
}
