using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DuckovItemAdder
{
    [Serializable]
    public sealed class PresetItemData
    {
        public int itemId;
        public int count;
    }

    [Serializable]
    public sealed class PresetSlotData
    {
        public string name;
        public string savedAtUtc;
        public List<PresetItemData> items = new List<PresetItemData>();
    }

    [Serializable]
    public sealed class PresetFileData
    {
        public int version = 1;
        public List<PresetSlotData> slots = new List<PresetSlotData>();
    }

    internal sealed class ItemPresetStore
    {
        public const int SlotCount = 5;
        public const int MaxItemCount = 9999;

        private readonly string _filePath;
        private readonly List<PresetSlotData> _slots = new List<PresetSlotData>();

        public ItemPresetStore()
        {
            string root = Application.persistentDataPath;
            if (string.IsNullOrEmpty(root))
            {
                root = Path.GetDirectoryName(Application.dataPath);
            }

            _filePath = Path.Combine(root, "DuckovItemAdder", "presets.json");
            Load();
        }

        public string FilePath
        {
            get { return _filePath; }
        }

        public IReadOnlyList<PresetSlotData> Slots
        {
            get { return _slots; }
        }

        public bool ReplaceSlot(int index, List<PresetItemData> items, out string error)
        {
            error = string.Empty;
            if (index < 0 || index >= _slots.Count)
            {
                error = "配置槽位无效。";
                return false;
            }

            PresetSlotData slot = _slots[index];
            List<PresetItemData> oldItems = slot.items;
            string oldSavedAt = slot.savedAtUtc;

            slot.items = NormalizeItems(items);
            slot.savedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(slot.name))
            {
                slot.name = "配置 " + (index + 1);
            }

            if (!TrySave(out error))
            {
                slot.items = oldItems;
                slot.savedAtUtc = oldSavedAt;
                return false;
            }

            return true;
        }

        public bool ClearSlot(int index, out string error)
        {
            error = string.Empty;
            if (index < 0 || index >= _slots.Count)
            {
                error = "配置槽位无效。";
                return false;
            }

            PresetSlotData slot = _slots[index];
            if (slot.items == null || slot.items.Count == 0)
            {
                return true;
            }

            List<PresetItemData> oldItems = slot.items;
            string oldSavedAt = slot.savedAtUtc;
            slot.items = new List<PresetItemData>();
            slot.savedAtUtc = string.Empty;

            if (!TrySave(out error))
            {
                slot.items = oldItems;
                slot.savedAtUtc = oldSavedAt;
                return false;
            }

            return true;
        }

        private void Load()
        {
            _slots.Clear();
            PresetFileData fileData = null;

            if (File.Exists(_filePath))
            {
                try
                {
                    string json = File.ReadAllText(_filePath, Encoding.UTF8);
                    fileData = PresetJson.DeserializeFile(json);
                    Debug.Log(
                        "[DuckovItemAdder] Preset file read: " + json.Length + " chars, "
                        + (fileData != null && fileData.slots != null ? fileData.slots.Count : 0)
                        + " raw slots.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[DuckovItemAdder] Could not read preset file " + _filePath + ": " + ex.Message);
                }
            }
            else
            {
                Debug.Log("[DuckovItemAdder] Preset file not found yet: " + _filePath);
            }

            if (fileData != null && fileData.slots != null)
            {
                int loadedCount = Math.Min(SlotCount, fileData.slots.Count);
                for (int i = 0; i < loadedCount; i++)
                {
                    _slots.Add(NormalizeSlot(fileData.slots[i], i));
                }
            }

            while (_slots.Count < SlotCount)
            {
                _slots.Add(CreateEmptySlot(_slots.Count));
            }

            int filled = 0;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].items.Count > 0)
                {
                    filled++;
                }
            }

            Debug.Log(
                "[DuckovItemAdder] Preset store ready: " + filled + " saved sets, file " + _filePath);
        }

        private static PresetSlotData NormalizeSlot(PresetSlotData source, int index)
        {
            if (source == null)
            {
                return CreateEmptySlot(index);
            }

            return new PresetSlotData
            {
                name = string.IsNullOrWhiteSpace(source.name) ? "配置 " + (index + 1) : source.name.Trim(),
                savedAtUtc = source.savedAtUtc ?? string.Empty,
                items = NormalizeItems(source.items)
            };
        }

        private static PresetSlotData CreateEmptySlot(int index)
        {
            return new PresetSlotData
            {
                name = "配置 " + (index + 1),
                savedAtUtc = string.Empty,
                items = new List<PresetItemData>()
            };
        }

        private static List<PresetItemData> NormalizeItems(List<PresetItemData> source)
        {
            var totals = new Dictionary<int, int>();
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    PresetItemData item = source[i];
                    if (item == null || item.itemId <= 0 || item.count <= 0)
                    {
                        continue;
                    }

                    int count = Math.Min(MaxItemCount, item.count);
                    if (totals.TryGetValue(item.itemId, out int existing))
                    {
                        totals[item.itemId] = Math.Min(MaxItemCount, existing + count);
                    }
                    else
                    {
                        totals[item.itemId] = count;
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

        private bool TrySave(out string error)
        {
            error = string.Empty;
            try
            {
                string directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var fileData = new PresetFileData
                {
                    version = 1,
                    slots = _slots
                };

                string json = PresetJson.SerializeFile(fileData);
                File.WriteAllText(_filePath, json, new UTF8Encoding(false));
                Debug.Log(
                    "[DuckovItemAdder] Preset file saved: " + _slots.Count + " slots, "
                    + json.Length + " chars.");
                return true;
            }
            catch (Exception ex)
            {
                error = "保存配置文件失败：" + ex.Message;
                Debug.LogWarning("[DuckovItemAdder] " + error + " (" + _filePath + ")");
                return false;
            }
        }
    }

    internal static class PresetJson
    {
        public static string SerializeFile(PresetFileData fileData)
        {
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"version\": ").Append(fileData != null ? fileData.version : 1).Append(",\n");
            builder.Append("  \"slots\": [");

            List<PresetSlotData> slots = fileData != null && fileData.slots != null
                ? fileData.slots
                : new List<PresetSlotData>();
            bool firstSlot = true;
            for (int i = 0; i < slots.Count; i++)
            {
                PresetSlotData slot = slots[i] ?? new PresetSlotData();
                if (!firstSlot)
                {
                    builder.Append(',');
                }

                firstSlot = false;
                builder.Append("\n    {\n");
                builder.Append("      \"name\": ").Append(Quote(slot.name)).Append(",\n");
                builder.Append("      \"savedAtUtc\": ").Append(Quote(slot.savedAtUtc)).Append(",\n");
                builder.Append("      \"items\": [");

                List<PresetItemData> items = slot.items ?? new List<PresetItemData>();
                bool firstItem = true;
                for (int j = 0; j < items.Count; j++)
                {
                    PresetItemData item = items[j];
                    if (item == null)
                    {
                        continue;
                    }

                    if (!firstItem)
                    {
                        builder.Append(',');
                    }

                    firstItem = false;
                    builder.Append("\n        { \"itemId\": ").Append(item.itemId)
                        .Append(", \"count\": ").Append(item.count).Append(" }");
                }

                if (!firstItem)
                {
                    builder.Append("\n      ");
                }

                builder.Append("]\n    }");
            }

            if (!firstSlot)
            {
                builder.Append("\n  ");
            }

            builder.Append("]\n}\n");
            return builder.ToString();
        }

        public static PresetFileData DeserializeFile(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new FormatException("配置文件为空。");
            }

            var reader = new Reader(json);
            var root = reader.ParseDocument() as Dictionary<string, object>;
            if (root == null)
            {
                throw new FormatException("配置文件的根节点不是对象。");
            }

            var fileData = new PresetFileData
            {
                version = GetInt(root, "version", 1),
                slots = new List<PresetSlotData>()
            };

            if (root.TryGetValue("slots", out object slotsValue) && slotsValue is List<object> slotList)
            {
                for (int i = 0; i < slotList.Count; i++)
                {
                    var slotData = slotList[i] as Dictionary<string, object>;
                    if (slotData == null)
                    {
                        fileData.slots.Add(null);
                        continue;
                    }

                    var slot = new PresetSlotData
                    {
                        name = GetString(slotData, "name"),
                        savedAtUtc = GetString(slotData, "savedAtUtc"),
                        items = new List<PresetItemData>()
                    };

                    if (slotData.TryGetValue("items", out object itemsValue) && itemsValue is List<object> itemList)
                    {
                        for (int j = 0; j < itemList.Count; j++)
                        {
                            var itemData = itemList[j] as Dictionary<string, object>;
                            if (itemData == null)
                            {
                                continue;
                            }

                            int itemId = GetInt(itemData, "itemId", 0);
                            int count = GetInt(itemData, "count", 0);
                            if (itemId > 0 && count > 0)
                            {
                                slot.items.Add(new PresetItemData
                                {
                                    itemId = itemId,
                                    count = count
                                });
                            }
                        }
                    }

                    fileData.slots.Add(slot);
                }
            }

            return fileData;
        }

        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "\"\"";
            }

            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\b':
                        builder.Append("\\b");
                        break;
                    case '\f':
                        builder.Append("\\f");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < 0x20)
                        {
                            builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(character);
                        }

                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static string GetString(Dictionary<string, object> data, string key)
        {
            if (!data.TryGetValue(key, out object value) || value == null)
            {
                return string.Empty;
            }

            string text = value as string;
            return text ?? value.ToString();
        }

        private static int GetInt(Dictionary<string, object> data, string key, int fallback)
        {
            if (!data.TryGetValue(key, out object value) || value == null)
            {
                return fallback;
            }

            if (value is double)
            {
                double number = (double)value;
                if (double.IsNaN(number) || double.IsInfinity(number)
                    || number < int.MinValue || number > int.MaxValue)
                {
                    return fallback;
                }

                return (int)number;
            }

            if (value is string text
                && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private sealed class Reader
        {
            private readonly string _text;
            private int _position;

            public Reader(string text)
            {
                _text = text ?? string.Empty;
            }

            public object ParseDocument()
            {
                SkipWhitespace();
                object value = ParseValue();
                SkipWhitespace();
                if (_position < _text.Length)
                {
                    throw Error("JSON 末尾存在多余内容");
                }

                return value;
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_position >= _text.Length)
                {
                    throw Error("JSON 意外结束");
                }

                char character = _text[_position];
                switch (character)
                {
                    case '{':
                        return ParseObject();
                    case '[':
                        return ParseArray();
                    case '"':
                        return ParseString();
                    case 't':
                        ExpectLiteral("true");
                        return true;
                    case 'f':
                        ExpectLiteral("false");
                        return false;
                    case 'n':
                        ExpectLiteral("null");
                        return null;
                    default:
                        if (character == '-' || IsDigit(character))
                        {
                            return ParseNumber();
                        }

                        throw Error("无法识别的 JSON 字符 '" + character + "'");
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                Expect('{');
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                if (TryConsume('}'))
                {
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (_position >= _text.Length || _text[_position] != '"')
                    {
                        throw Error("对象的键必须是字符串");
                    }

                    string key = ParseString();
                    Expect(':');
                    result[key] = ParseValue();
                    SkipWhitespace();
                    if (_position >= _text.Length)
                    {
                        throw Error("对象缺少结束的 }");
                    }

                    char separator = _text[_position++];
                    if (separator == '}')
                    {
                        break;
                    }

                    if (separator != ',')
                    {
                        throw Error("对象成员之间缺少逗号");
                    }
                }

                return result;
            }

            private List<object> ParseArray()
            {
                Expect('[');
                var result = new List<object>();
                if (TryConsume(']'))
                {
                    return result;
                }

                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhitespace();
                    if (_position >= _text.Length)
                    {
                        throw Error("数组缺少结束的 ]");
                    }

                    char separator = _text[_position++];
                    if (separator == ']')
                    {
                        break;
                    }

                    if (separator != ',')
                    {
                        throw Error("数组元素之间缺少逗号");
                    }
                }

                return result;
            }

            private string ParseString()
            {
                Expect('"');
                var builder = new StringBuilder();
                while (_position < _text.Length)
                {
                    char character = _text[_position++];
                    if (character == '"')
                    {
                        return builder.ToString();
                    }

                    if (character == '\\')
                    {
                        if (_position >= _text.Length)
                        {
                            throw Error("转义字符不完整");
                        }

                        char escaped = _text[_position++];
                        switch (escaped)
                        {
                            case '"':
                                builder.Append('"');
                                break;
                            case '\\':
                                builder.Append('\\');
                                break;
                            case '/':
                                builder.Append('/');
                                break;
                            case 'b':
                                builder.Append('\b');
                                break;
                            case 'f':
                                builder.Append('\f');
                                break;
                            case 'n':
                                builder.Append('\n');
                                break;
                            case 'r':
                                builder.Append('\r');
                                break;
                            case 't':
                                builder.Append('\t');
                                break;
                            case 'u':
                                if (_position + 4 > _text.Length)
                                {
                                    throw Error("Unicode 转义不完整");
                                }

                                string hex = _text.Substring(_position, 4);
                                if (!ushort.TryParse(
                                        hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
                                {
                                    throw Error("Unicode 转义无效");
                                }

                                builder.Append((char)code);
                                _position += 4;
                                break;
                            default:
                                throw Error("不支持的转义字符 \\" + escaped);
                        }
                    }
                    else
                    {
                        if (character < 0x20)
                        {
                            throw Error("字符串中包含未转义的控制字符");
                        }

                        builder.Append(character);
                    }
                }

                throw Error("字符串缺少结束引号");
            }

            private double ParseNumber()
            {
                int start = _position;
                if (_text[_position] == '-')
                {
                    _position++;
                }

                int integerStart = _position;
                while (_position < _text.Length && IsDigit(_text[_position]))
                {
                    _position++;
                }

                if (_position == integerStart)
                {
                    throw Error("数字格式无效");
                }

                if (_position < _text.Length && _text[_position] == '.')
                {
                    _position++;
                    int fractionStart = _position;
                    while (_position < _text.Length && IsDigit(_text[_position]))
                    {
                        _position++;
                    }

                    if (_position == fractionStart)
                    {
                        throw Error("数字的小数部分无效");
                    }
                }

                if (_position < _text.Length && (_text[_position] == 'e' || _text[_position] == 'E'))
                {
                    _position++;
                    if (_position < _text.Length && (_text[_position] == '+' || _text[_position] == '-'))
                    {
                        _position++;
                    }

                    int exponentStart = _position;
                    while (_position < _text.Length && IsDigit(_text[_position]))
                    {
                        _position++;
                    }

                    if (_position == exponentStart)
                    {
                        throw Error("数字的指数部分无效");
                    }
                }

                string token = _text.Substring(start, _position - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    throw Error("数字格式无效");
                }

                return value;
            }

            private void ExpectLiteral(string literal)
            {
                SkipWhitespace();
                if (_position + literal.Length > _text.Length
                    || string.CompareOrdinal(_text, _position, literal, 0, literal.Length) != 0)
                {
                    throw Error("无效的字面量");
                }

                _position += literal.Length;
            }

            private void Expect(char expected)
            {
                SkipWhitespace();
                if (_position >= _text.Length || _text[_position] != expected)
                {
                    throw Error("缺少 '" + expected + "'");
                }

                _position++;
            }

            private bool TryConsume(char expected)
            {
                SkipWhitespace();
                if (_position < _text.Length && _text[_position] == expected)
                {
                    _position++;
                    return true;
                }

                return false;
            }

            private void SkipWhitespace()
            {
                while (_position < _text.Length
                       && (char.IsWhiteSpace(_text[_position]) || _text[_position] == '\uFEFF'))
                {
                    _position++;
                }
            }

            private static bool IsDigit(char character)
            {
                return character >= '0' && character <= '9';
            }

            private FormatException Error(string message)
            {
                return new FormatException(message + "（位置 " + _position + "）");
            }
        }
    }
}
