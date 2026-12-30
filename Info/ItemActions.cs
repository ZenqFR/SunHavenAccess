using UnityEngine;
using UnityEngine.EventSystems;
using Wish;
using SunHavenAccess.Menus;
using SunHavenAccess.Speech;
using SunHavenAccess.Util;

namespace SunHavenAccess.Info
{
    /// <summary>
    /// Valider sur un objet ou un emplacement, et DIRE ce qui s'est passé.
    ///
    /// Le mod répondait « Activé. » à tout. Or le même geste prend, pose, échange, envoie dans un
    /// coffre ou dans la barre d'action — et, sans l'écran, seul le résultat permet de savoir ce
    /// qu'on tient. Le clic droit, lui, ne faisait rien du tout : `ItemIcon` n'écoute pas le clic
    /// de souris simulé mais `OnOpen`, qu'on appelle donc directement (manger, équiper, ou prendre
    /// un seul objet dans un coffre).
    /// </summary>
    internal static class ItemActions
    {
        /// <summary>Délai avant de parler : laisser passer les annonces que l'action déclenche.</summary>
        private const float Delay = 0.12f;

        private static string _pending;
        private static float _speakAt;

        private readonly struct Stack
        {
            public readonly int Id;
            public readonly int Amount;
            public Stack(int id, int amount) { Id = id; Amount = amount; }
            public bool Empty => Id <= 0 || Amount <= 0;
            public bool Same(Stack other) => Id == other.Id && Amount == other.Amount;

            public string Text
            {
                get
                {
                    string name = TextUtil.Clean(ItemNames.Get(Id))
                                  ?? Localization.Language.T("objet", "item");
                    return Amount > 1 ? $"{Amount} {name}" : name;
                }
            }
        }

        private static Stack Held()
        {
            ItemIcon icon = Inventory.CurrentItemIcon;
            if (icon == null || icon.item == null) return default;
            return new Stack(icon.item.ID(), icon.amount);
        }

        private static Stack Content(Slot slot)
        {
            if (slot == null || slot.inventory?.Items == null) return default;
            if (slot.slotNumber < 0 || slot.slotNumber >= slot.inventory.Items.Count) return default;
            SlotItemData data = slot.inventory.Items[slot.slotNumber];
            if (data?.item == null) return default;
            return new Stack(data.item.ID(), data.amount);
        }

        /// <summary>
        /// Traite l'élément s'il s'agit d'un objet ou d'un emplacement d'inventaire. Renvoie false
        /// pour tout le reste (boutons, onglets...), que l'appelant active comme d'habitude.
        /// </summary>
        internal static bool TryActivate(GameObject selected, bool secondary)
        {
            if (selected == null) return false;

            ItemIcon icon = selected.GetComponent<ItemIcon>();
            Slot slot = selected.GetComponent<Slot>();
            if (icon == null && slot == null) return false;

            if (slot == null) slot = icon.slot;
            if (icon == null) icon = slot.GetComponentInChildren<ItemIcon>();
            if (icon != null && (icon == Inventory.CurrentItemIcon || icon.item == null || icon.item.ID() <= 0))
                icon = null;

            Stack heldBefore = Held();
            Stack before = Content(slot);
            ZoneNavigator.Zone zone = slot != null
                ? ZoneNavigator.ClassifyZone(slot.gameObject)
                : ZoneNavigator.Zone.None;

            if (icon == null && heldBefore.Empty)
            {
                Say(Localization.Language.T("Emplacement vide.", "Empty slot."));
                return true;
            }

            FocusReader.Mute(Delay);
            TooltipReader.Mute(Delay);

            var data = new BaseEventData(EventSystem.current);
            if (icon != null)
            {
                if (secondary) icon.OnOpen(data);
                else icon.OnSubmit(data);
            }
            else
            {
                slot.OnSubmit(data);
            }

            Say(Outcome(heldBefore, Held(), before, Content(slot), zone, secondary));
            return true;
        }

        private static string Outcome(Stack heldBefore, Stack held, Stack before, Stack after,
                                      ZoneNavigator.Zone zone, bool secondary)
        {
            if (heldBefore.Empty)
            {
                if (!held.Empty)
                {
                    return after.Empty
                        ? Localization.Language.T($"En main : {held.Text}.", $"Holding {held.Text}.")
                        : Localization.Language.T(
                            $"En main : {held.Text}. Reste {after.Text}.",
                            $"Holding {held.Text}. {after.Text} left.");
                }

                if (before.Same(after))
                {
                    return Localization.Language.T("Rien ne s'est passé : pas de place, ou objet verrouillé.",
                                                   "Nothing happened: no room, or the item is locked.");
                }

                // La pile a quitté l'emplacement sans passer par la main : transfert ou usage.
                if (secondary && !ChestState.IsOpen)
                {
                    return after.Empty
                        ? Localization.Language.T($"{before.Text} utilisé ou équipé.", $"{before.Text} used or equipped.")
                        : Localization.Language.T($"Utilisé. Reste {after.Text}.", $"Used. {after.Text} left.");
                }

                string sent = after.Empty || after.Id != before.Id
                    ? before.Text
                    : new Stack(before.Id, before.Amount - after.Amount).Text;

                if (zone == ZoneNavigator.Zone.Chest)
                    return Localization.Language.T($"{sent} dans le sac.", $"{sent} moved to the backpack.");
                if (ChestState.IsOpen)
                    return Localization.Language.T($"{sent} dans le coffre.", $"{sent} moved to the chest.");
                if (zone == ZoneNavigator.Zone.ActionBar)
                    return Localization.Language.T($"{sent} dans le sac.", $"{sent} moved to the backpack.");
                if (zone == ZoneNavigator.Zone.Equipment)
                    return Localization.Language.T($"{sent} retiré.", $"{sent} unequipped.");

                return secondary
                    ? Localization.Language.T($"{sent} équipé.", $"{sent} equipped.")
                    : Localization.Language.T($"{sent} dans la barre d'action.", $"{sent} moved to the action bar.");
            }

            if (held.Empty)
                return Localization.Language.T($"{heldBefore.Text} posé.", $"{heldBefore.Text} placed.");

            if (held.Id != heldBefore.Id)
                return Localization.Language.T(
                    $"{heldBefore.Text} posé. En main : {held.Text}.",
                    $"{heldBefore.Text} placed. Holding {held.Text}.");

            if (held.Amount != heldBefore.Amount)
                return Localization.Language.T($"En main : {held.Text}.", $"Holding {held.Text}.");

            return Localization.Language.T("Impossible de poser ici.", "Cannot place that here.");
        }

        private static void Say(string message)
        {
            _pending = message;
            _speakAt = Time.unscaledTime + Delay;
        }

        private static GameObject _reselect;
        private static float _reselectAt;

        /// <summary>
        /// À appeler AVANT un tri ou un rangement. Le jeu recrée alors les icônes : la sélection
        /// s'échappait (jusque sur les boutons de couleur du coffre) et son annonce coupait le
        /// compte-rendu. On retient l'emplacement, on se tait, puis on y revient.
        /// </summary>
        internal static void KeepPlace()
        {
            FocusReader.Mute(0.5f);
            TooltipReader.Mute(0.5f);

            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null) return;

            Slot slot = selected.GetComponent<Slot>();
            ItemIcon icon = selected.GetComponent<ItemIcon>();
            if (slot == null && icon != null) slot = icon.slot;
            if (slot == null) return;

            _reselect = slot.gameObject;
            _reselectAt = Time.unscaledTime + 0.15f;
        }

        /// <summary>Coût nul tant qu'aucune action n'attend son compte-rendu.</summary>
        internal static void Tick()
        {
            if (_reselect != null && Time.unscaledTime >= _reselectAt)
            {
                if (EventSystem.current != null && _reselect.activeInHierarchy)
                    EventSystem.current.SetSelectedGameObject(_reselect);
                _reselect = null;
            }

            if (_pending == null || Time.unscaledTime < _speakAt) return;
            string message = _pending;
            _pending = null;
            TolkSpeech.Speak(message, true);
        }
    }
}
