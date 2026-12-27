using System;
using System.Collections.Generic;
using Duckov.Utilities;
using ItemStatsSystem;
using ItemStatsSystem.Items;
using UnityEngine;

namespace DuckovItemAdder
{
    internal sealed class ItemEntry
    {
        public int Id;
        public string DisplayName;
        public string InternalName;
        public Sprite Icon;
        public string[] TagNames;
        public int PrimaryCategory;
    }

    internal sealed class ItemAdderResult
    {
        public bool Success { get; }
        public string Message { get; }

        public ItemAdderResult(bool success, string message)
        {
            Success = success;
            Message = message;
        }
    }

    internal static class ItemAdderService
    {
        public const int MinQuantity = 1;
        public const int MaxQuantity = 99;

        public static List<ItemEntry> LoadCatalog()
        {
            var result = new List<ItemEntry>();
            var entriesByInternalName = new Dictionary<string, ItemEntry>(StringComparer.OrdinalIgnoreCase);
            var filter = new ItemFilter
            {
                minQuality = int.MinValue,
                maxQuality = int.MaxValue
            };

            int[] ids = ItemAssetsCollection.GetAllTypeIds(filter);
            if (ids == null)
            {
                return result;
            }

            int fallbackNameCount = 0;
            int unresolvedIconCount = 0;
            int familyIconCount = 0;
            int representativeIconCount = 0;

            foreach (int id in ids)
            {
                if (id <= 0)
                {
                    continue;
                }

                ItemMetaData metaData;
                try
                {
                    metaData = ItemAssetsCollection.GetMetaData(id);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[DuckovItemAdder] Failed to read item metadata for id " + id + ": " + ex.Message);
                    continue;
                }

                if (metaData.id <= 0)
                {
                    continue;
                }

                Item prefab = null;
                try
                {
                    prefab = ItemAssetsCollection.GetPrefab(id);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[DuckovItemAdder] Failed to read item prefab for id " + id + ": " + ex.Message);
                }

                string internalName = NormalizeInternalName(metaData.Name);
                if (string.IsNullOrEmpty(internalName) && prefab != null)
                {
                    internalName = NormalizeInternalName(prefab.name);
                }

                if (internalName.IndexOf("Template", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                string displayName = ResolveDisplayName(metaData, prefab, internalName, id, out bool usedFallback);
                if (usedFallback)
                {
                    fallbackNameCount++;
                }

                Sprite icon = ResolveIcon(metaData, prefab);
                string[] tagNames = CollectTagNames(metaData, prefab);

                var entry = new ItemEntry
                {
                    Id = id,
                    DisplayName = displayName,
                    InternalName = internalName,
                    Icon = icon,
                    TagNames = tagNames
                };

                result.Add(entry);
                if (!string.IsNullOrEmpty(internalName) && !entriesByInternalName.ContainsKey(internalName))
                {
                    entriesByInternalName[internalName] = entry;
                }
            }

            // A few attachments and the older ammo families exist in the item database without
            // their own icon. Reuse the icon of the closest existing member of the same family.
            for (int i = 0; i < result.Count; i++)
            {
                ItemEntry entry = result[i];
                if (entry.Icon != null)
                {
                    continue;
                }

                string[] sourceNames = GetFallbackIconSources(entry.InternalName);
                for (int sourceIndex = 0; sourceIndex < sourceNames.Length; sourceIndex++)
                {
                    if (entriesByInternalName.TryGetValue(sourceNames[sourceIndex], out ItemEntry source) &&
                        source.Icon != null)
                    {
                        entry.Icon = source.Icon;
                        familyIconCount++;
                        break;
                    }
                }
            }

            for (int i = 0; i < result.Count; i++)
            {
                result[i].PrimaryCategory = FindPrimaryCategory(result[i]);
            }

            // The game has no dedicated art for some old items. Borrow an actual in-game item icon
            // from the same category, preferring the item with the most matching tags.
            var candidatesByCategory = new Dictionary<int, List<ItemEntry>>();
            for (int i = 0; i < result.Count; i++)
            {
                ItemEntry candidate = result[i];
                if (candidate.Icon == null || candidate.PrimaryCategory < 0)
                {
                    continue;
                }

                if (!candidatesByCategory.TryGetValue(candidate.PrimaryCategory, out List<ItemEntry> candidates))
                {
                    candidates = new List<ItemEntry>();
                    candidatesByCategory[candidate.PrimaryCategory] = candidates;
                }

                candidates.Add(candidate);
            }

            for (int i = 0; i < result.Count; i++)
            {
                ItemEntry entry = result[i];
                if (entry.Icon != null || entry.PrimaryCategory < 0)
                {
                    continue;
                }

                if (!candidatesByCategory.TryGetValue(entry.PrimaryCategory, out List<ItemEntry> candidates) ||
                    candidates.Count == 0)
                {
                    continue;
                }

                ItemEntry bestCandidate = null;
                int bestSharedTagCount = 0;
                for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
                {
                    ItemEntry candidate = candidates[candidateIndex];
                    int sharedTagCount = CountSharedTags(entry, candidate);
                    if (sharedTagCount > bestSharedTagCount)
                    {
                        bestSharedTagCount = sharedTagCount;
                        bestCandidate = candidate;
                    }
                }

                if (bestCandidate == null)
                {
                    bestCandidate = candidates[0];
                }

                entry.Icon = bestCandidate.Icon;
                representativeIconCount++;
            }

            for (int i = 0; i < result.Count; i++)
            {
                if (result[i].Icon == null)
                {
                    unresolvedIconCount++;
                }
            }

            result.Sort((left, right) => left.Id.CompareTo(right.Id));
            if (result.Count > 0)
            {
                Debug.Log(
                    "[DuckovItemAdder] Catalog loaded: " + result.Count +
                    " items, display-name fallbacks: " + fallbackNameCount +
                    ", family icons: " + familyIconCount +
                    ", representative icons: " + representativeIconCount +
                    ", unresolved icons: " + unresolvedIconCount + ".");
            }

            return result;
        }

        public static ItemAdderResult AddItem(int typeId, int quantity, Sprite resolvedIcon)
        {
            if (CharacterMainControl.Main == null)
            {
                return new ItemAdderResult(false, "当前没有可用的玩家角色，请先进入存档。");
            }

            ItemMetaData metaData;
            try
            {
                metaData = ItemAssetsCollection.GetMetaData(typeId);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return new ItemAdderResult(false, "读取物品信息失败：" + ex.Message);
            }

            if (metaData.id <= 0)
            {
                return new ItemAdderResult(false, "物品不存在或已被移除。");
            }

            quantity = Math.Max(MinQuantity, Math.Min(MaxQuantity, quantity));
            int remaining = quantity;
            int added = 0;
            string displayName = ResolveDisplayName(metaData, null, NormalizeInternalName(metaData.Name), typeId, out _);

            while (remaining > 0)
            {
                try
                {
                    Item item = ItemAssetsCollection.InstantiateSync(typeId);
                    if (item == null)
                    {
                        return new ItemAdderResult(false, "创建物品失败：" + displayName);
                    }

                    int itemMaxStack = Math.Max(1, item.MaxStackCount);
                    int stack = item.Stackable ? Math.Min(remaining, itemMaxStack) : 1;
                    if (item.Stackable && stack > 1)
                    {
                        item.StackCount = stack;
                    }

                    if (resolvedIcon != null && IsPlaceholderIcon(item.Icon))
                    {
                        item.Icon = resolvedIcon;
                    }

                    ItemUtilities.SendToPlayer(item, false, true);
                    added += stack;
                    remaining -= stack;
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    if (added > 0)
                    {
                        return new ItemAdderResult(false, "已添加 " + added + " 个，后续添加失败：" + ex.Message);
                    }

                    return new ItemAdderResult(false, "添加物品失败：" + ex.Message);
                }
            }

            Debug.Log("[DuckovItemAdder] Added " + added + " x " + displayName + " (id " + typeId + ").");
            return new ItemAdderResult(true, "已添加 " + displayName + " ×" + added + "（优先背包，满则仓库）。");
        }

        public static List<PresetItemData> CaptureCurrentLoadout()
        {
            CharacterMainControl main = CharacterMainControl.Main;
            if (main == null)
            {
                throw new InvalidOperationException("当前没有可用的玩家角色，请先进入存档。");
            }

            Item characterItem = main.CharacterItem;
            if (characterItem == null)
            {
                throw new InvalidOperationException("当前角色数据尚未初始化。");
            }

            var totals = new Dictionary<int, int>();
            var seenItems = new HashSet<Item>();

            Inventory backpack = characterItem.Inventory;
            if (backpack != null)
            {
                foreach (Item item in backpack)
                {
                    AddToLoadout(item, totals, seenItems);
                }
            }

            if (characterItem.Slots != null)
            {
                foreach (Slot slot in characterItem.Slots)
                {
                    if (slot != null)
                    {
                        AddToLoadout(slot.Content, totals, seenItems);
                    }
                }
            }

            var result = new List<PresetItemData>(totals.Count);
            foreach (KeyValuePair<int, int> pair in totals)
            {
                result.Add(new PresetItemData
                {
                    itemId = pair.Key,
                    count = pair.Value
                });
            }

            result.Sort((left, right) => left.itemId.CompareTo(right.itemId));
            return result;
        }

        private static void AddToLoadout(
            Item item,
            Dictionary<int, int> totals,
            HashSet<Item> seenItems)
        {
            if (item == null || item.TypeID <= 0 || !seenItems.Add(item))
            {
                return;
            }

            int count = item.Stackable ? Math.Max(1, item.StackCount) : 1;
            if (totals.TryGetValue(item.TypeID, out int existing))
            {
                totals[item.TypeID] = Math.Min(ItemPresetStore.MaxItemCount, existing + count);
            }
            else
            {
                totals[item.TypeID] = Math.Min(ItemPresetStore.MaxItemCount, count);
            }
        }

        private static string ResolveDisplayName(
            ItemMetaData metaData,
            Item prefab,
            string internalName,
            int typeId,
            out bool usedFallback)
        {
            string prefabName = null;
            if (prefab != null)
            {
                try
                {
                    prefabName = prefab.DisplayName;
                }
                catch
                {
                    prefabName = null;
                }
            }

            string metadataName = null;
            try
            {
                metadataName = metaData.DisplayName;
            }
            catch
            {
                metadataName = null;
            }

            if (IsUsableDisplayName(prefabName))
            {
                usedFallback = false;
                return prefabName.Trim();
            }

            if (IsUsableDisplayName(metadataName))
            {
                usedFallback = false;
                return metadataName.Trim();
            }

            usedFallback = true;
            string knownName = GetKnownDisplayName(internalName);
            if (!string.IsNullOrEmpty(knownName))
            {
                return knownName;
            }

            string humanized = HumanizeInternalName(internalName);
            if (!string.IsNullOrEmpty(humanized))
            {
                return humanized;
            }

            return "未命名物品 #" + typeId;
        }

        private static Sprite ResolveIcon(ItemMetaData metaData, Item prefab)
        {
            if (prefab != null)
            {
                try
                {
                    if (!IsPlaceholderIcon(prefab.Icon))
                    {
                        return prefab.Icon;
                    }
                }
                catch
                {
                    // Fall through to the cached metadata icon.
                }
            }

            return IsPlaceholderIcon(metaData.icon) ? null : metaData.icon;
        }

        internal static bool IsPlaceholderIcon(Sprite sprite)
        {
            return sprite == null ||
                   string.Equals(sprite.name, "cross", StringComparison.OrdinalIgnoreCase);
        }

        private static string[] CollectTagNames(ItemMetaData metaData, Item prefab)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            if (metaData.tags != null)
            {
                for (int i = 0; i < metaData.tags.Length; i++)
                {
                    Tag tag = metaData.tags[i];
                    if (tag != null && !string.IsNullOrEmpty(tag.name))
                    {
                        names.Add(tag.name);
                    }
                }
            }

            if (prefab != null && prefab.Tags != null)
            {
                foreach (Tag tag in prefab.Tags)
                {
                    if (tag != null && !string.IsNullOrEmpty(tag.name))
                    {
                        names.Add(tag.name);
                    }
                }
            }

            if (names.Count == 0)
            {
                return new string[0];
            }

            var result = new string[names.Count];
            names.CopyTo(result);
            return result;
        }

        private static string NormalizeInternalName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            string result = name.Trim();
            if (result.StartsWith("Item_", StringComparison.Ordinal))
            {
                result = result.Substring(5);
            }

            return result;
        }

        private static string HumanizeInternalName(string internalName)
        {
            if (string.IsNullOrEmpty(internalName))
            {
                return string.Empty;
            }

            return internalName.Replace('_', ' ').Trim();
        }

        private static bool IsUsableDisplayName(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return false;
            }

            string value = displayName.Trim();
            if (value.StartsWith("Item_", StringComparison.Ordinal))
            {
                return false;
            }

            bool hasMeaningfulCharacter = false;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (char.IsWhiteSpace(character))
                {
                    continue;
                }

                if (character != '?' && character != '？')
                {
                    hasMeaningfulCharacter = true;
                    break;
                }
            }

            return hasMeaningfulCharacter;
        }

        private static string GetKnownDisplayName(string internalName)
        {
            switch (internalName)
            {
                case "EnemyGun_Spider_Rifle":
                    return "蜘蛛步枪";
                case "EnemyGun_Spider_Ring":
                    return "蜘蛛环形枪";
                case "EGun_Magic_Ring":
                    return "魔法环形枪";
                case "Muzzle_AR_SIL_2":
                    return "步枪消音器 II";
                case "Muzzle_SNP_REC_2":
                    return "狙击枪制退器-均衡 B";
                case "Muzzle_SNP_SIL_2":
                    return "狙击枪消音器 II";
                case "Muzzle_SNP_SIL_3":
                    return "狙击枪消音器 III";
                default:
                    return null;
            }
        }

        private static string[] GetFallbackIconSources(string internalName)
        {
            switch (internalName)
            {
                case "Muzzle_AR_SIL_2":
                    return new[] { "Muzzle_AR_SIL_1" };
                case "Muzzle_SNP_REC_2":
                    return new[] { "Muzzle_SNP_REC_1" };
                case "Muzzle_SNP_SIL_2":
                case "Muzzle_SNP_SIL_3":
                    return new[] { "Muzzle_SNP_SIL_1" };
            }

            if (TryGetLegacyAmmoIconTarget(internalName, out string target, out string normalTarget))
            {
                if (!string.Equals(target, normalTarget, StringComparison.Ordinal))
                {
                    return new[] { target, normalTarget };
                }

                return new[] { target };
            }

            return new string[0];
        }

        private static bool TryGetLegacyAmmoIconTarget(
            string internalName,
            out string target,
            out string normalTarget)
        {
            string oldPrefix;
            string newPrefix;

            if (internalName.StartsWith("Bullet_AR_S_", StringComparison.Ordinal))
            {
                oldPrefix = "Bullet_AR_S_";
                newPrefix = "Bullet_SMG_";
            }
            else if (internalName.StartsWith("Bullet_AR_L_", StringComparison.Ordinal))
            {
                oldPrefix = "Bullet_AR_L_";
                newPrefix = "Bullet_BR_";
            }
            else if (internalName.StartsWith("Bullet_Sniper_", StringComparison.Ordinal))
            {
                oldPrefix = "Bullet_Sniper_";
                newPrefix = "Bullet_SNP_";
            }
            else if (internalName.StartsWith("Bullet_SHOT_", StringComparison.Ordinal))
            {
                oldPrefix = "Bullet_SHOT_";
                newPrefix = "Bullet_SHT_";
            }
            else
            {
                target = null;
                normalTarget = null;
                return false;
            }

            string suffix = internalName.Substring(oldPrefix.Length);
            target = newPrefix + suffix;
            normalTarget = newPrefix + "Normal";
            return true;
        }

        private static int FindPrimaryCategory(ItemEntry entry)
        {
            for (int i = 1; i < ItemCategories.Definitions.Length; i++)
            {
                if (ItemCategories.Definitions[i].Matches(entry))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int CountSharedTags(ItemEntry left, ItemEntry right)
        {
            if (left == null || right == null || left.TagNames == null || right.TagNames == null)
            {
                return 0;
            }

            int shared = 0;
            for (int leftIndex = 0; leftIndex < left.TagNames.Length; leftIndex++)
            {
                string leftTag = left.TagNames[leftIndex];
                for (int rightIndex = 0; rightIndex < right.TagNames.Length; rightIndex++)
                {
                    if (string.Equals(leftTag, right.TagNames[rightIndex], StringComparison.Ordinal))
                    {
                        shared++;
                        break;
                    }
                }
            }

            return shared;
        }
    }
}
