using System;

namespace DuckovItemAdder
{
    internal sealed class ItemCategory
    {
        public string Key { get; }
        public string[] RequiredTags { get; }

        public ItemCategory(string key, params string[] requiredTags)
        {
            Key = key;
            RequiredTags = requiredTags ?? new string[0];
        }

        public bool Matches(ItemEntry entry)
        {
            if (RequiredTags.Length == 0)
            {
                return true;
            }

            if (entry == null || entry.TagNames == null || entry.TagNames.Length == 0)
            {
                return false;
            }

            for (int requiredIndex = 0; requiredIndex < RequiredTags.Length; requiredIndex++)
            {
                string requiredTag = RequiredTags[requiredIndex];
                for (int itemIndex = 0; itemIndex < entry.TagNames.Length; itemIndex++)
                {
                    if (string.Equals(requiredTag, entry.TagNames[itemIndex], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    internal static class ItemCategories
    {
        // Order, labels and tag sets follow the storage filter bar of game version 2.3.30.
        public static readonly ItemCategory[] Definitions =
        {
            new ItemCategory("All"),
            new ItemCategory("Weapon", "Weapon", "MeleeWeapon"),
            new ItemCategory("Bullet", "Bullet", "Explosive"),
            new ItemCategory("Equipment", "Equipment"),
            new ItemCategory("Accessory", "Accessory"),
            new ItemCategory("Totem", "Totem"),
            new ItemCategory("Medic", "Medic", "Injector"),
            new ItemCategory("Food", "Food", "Crop", "Seed", "Fish"),
            new ItemCategory(
                "Other",
                "Cash",
                "Tool",
                "SoulCube",
                "Daily",
                "Continer",
                "Electric",
                "Explosive",
                "Formula",
                "Information",
                "Key",
                "Luxury",
                "Quest",
                "Special",
                "SpecialKey",
                "Gem",
                "MiniGame",
                "Bait",
                "Shit")
        };
    }
}
