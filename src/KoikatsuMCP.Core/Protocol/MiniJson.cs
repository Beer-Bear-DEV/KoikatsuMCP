using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace KoikatsuMCP.Core.Protocol
{
    public static class MiniJson
    {
        public static object Deserialize(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            if (json[0] == '\uFEFF') json = json.Substring(1);
            return new Parser(json).ParseValue();
        }

        public static string Serialize(object obj)
        {
            var sb = new StringBuilder(256);
            SerializeValue(obj, sb);
            return sb.ToString();
        }

        private sealed class Parser
        {
            private readonly string _json;
            private int _pos;

            public Parser(string json)
            {
                _json = json;
                _pos = 0;
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _json.Length) return null;

                char c = _json[_pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': return ParseLiteral("true", true);
                    case 'f': return ParseLiteral("false", false);
                    case 'n': return ParseLiteral("null", null);
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw new FormatException("Unexpected character '" + c + "' at JSON position " + _pos);
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                _pos++; // '{'
                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (_pos < _json.Length)
                {
                    SkipWhitespace();
                    if (_pos >= _json.Length || _json[_pos] != '"')
                    {
                        throw new FormatException("Expected string key at JSON position " + _pos);
                    }
                    string key = ParseString();
                    SkipWhitespace();
                    if (_pos >= _json.Length || _json[_pos] != ':')
                    {
                        throw new FormatException("Expected ':' after key '" + key + "' at JSON position " + _pos);
                    }
                    _pos++; // ':'
                    object val = ParseValue();
                    dict[key] = val;

                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == '}')
                    {
                        _pos++;
                        return dict;
                    }
                    throw new FormatException("Expected ',' or '}' at JSON position " + _pos);
                }
                throw new FormatException("Unterminated JSON object.");
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _pos++; // '['
                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (_pos < _json.Length)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == ']')
                    {
                        _pos++;
                        return list;
                    }
                    throw new FormatException("Expected ',' or ']' at JSON position " + _pos);
                }
                throw new FormatException("Unterminated JSON array.");
            }

            private string ParseString()
            {
                var sb = new StringBuilder();
                _pos++; // opening '"'
                while (_pos < _json.Length)
                {
                    char c = _json[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (_pos >= _json.Length) throw new FormatException("Unterminated escape sequence.");
                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _json.Length) throw new FormatException("Incomplete \\uXXXX escape.");
                                string hex = _json.Substring(_pos, 4);
                                _pos += 4;
                                sb.Append((char)Convert.ToInt32(hex, 16));
                                break;
                            default:
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private object ParseNumber()
            {
                int start = _pos;
                if (_json[_pos] == '-') _pos++;
                while (_pos < _json.Length && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                bool isFloat = false;
                if (_pos < _json.Length && _json[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    while (_pos < _json.Length && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                }
                if (_pos < _json.Length && (_json[_pos] == 'e' || _json[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _json.Length && (_json[_pos] == '+' || _json[_pos] == '-')) _pos++;
                    while (_pos < _json.Length && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                }

                string raw = _json.Substring(start, _pos - start);
                if (!isFloat)
                {
                    long lval;
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out lval))
                    {
                        return lval;
                    }
                }
                double dval;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dval))
                {
                    return dval;
                }
                throw new FormatException("Invalid JSON number '" + raw + "'");
            }

            private object ParseLiteral(string literal, object value)
            {
                if (_pos + literal.Length <= _json.Length &&
                    string.CompareOrdinal(_json, _pos, literal, 0, literal.Length) == 0)
                {
                    _pos += literal.Length;
                    return value;
                }
                throw new FormatException("Invalid JSON literal at position " + _pos);
            }

            private void SkipWhitespace()
            {
                while (_pos < _json.Length)
                {
                    char c = _json[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') _pos++;
                    else break;
                }
            }
        }

        private static void SerializeValue(object value, StringBuilder sb)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            string str = value as string;
            if (str != null)
            {
                SerializeString(str, sb);
                return;
            }

            if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
                return;
            }

            if (value is int || value is long || value is short || value is byte || value is sbyte || value is uint || value is ulong)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            if (value is float)
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
                else sb.Append(Math.Round(f, 5).ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is decimal)
            {
                sb.Append(((decimal)value).ToString(CultureInfo.InvariantCulture));
                return;
            }

            var dict = value as IDictionary;
            if (dict != null)
            {
                SerializeObject(dict, sb);
                return;
            }

            var list = value as IEnumerable;
            if (list != null)
            {
                SerializeArray(list, sb);
                return;
            }

            SerializeString(value.ToString(), sb);
        }

        private static void SerializeObject(IDictionary dict, StringBuilder sb)
        {
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict)
            {
                if (!first) sb.Append(',');
                SerializeString(entry.Key != null ? entry.Key.ToString() : string.Empty, sb);
                sb.Append(':');
                SerializeValue(entry.Value, sb);
                first = false;
            }
            sb.Append('}');
        }

        private static void SerializeArray(IEnumerable list, StringBuilder sb)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in list)
            {
                if (!first) sb.Append(',');
                SerializeValue(item, sb);
                first = false;
            }
            sb.Append(']');
        }

        private static void SerializeString(string str, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < str.Length; i++)
            {
                char c = str[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }

    public static class JsonArgs
    {
        public static Dictionary<string, object> AsObject(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> AsList(object value)
        {
            return value as List<object>;
        }

        public static bool HasKey(Dictionary<string, object> args, string key)
        {
            return args != null && args.ContainsKey(key) && args[key] != null;
        }

        public static string GetString(Dictionary<string, object> args, string key, string defaultValue = null)
        {
            if (args == null) return defaultValue;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return defaultValue;
            return val.ToString();
        }

        public static int GetInt(Dictionary<string, object> args, string key, int defaultValue = 0)
        {
            if (args == null) return defaultValue;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return defaultValue;
            int parsed;
            if (TryToInt(val, out parsed)) return parsed;
            return defaultValue;
        }

        public static int? GetNullableInt(Dictionary<string, object> args, string key)
        {
            if (args == null) return null;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return null;
            int parsed;
            return TryToInt(val, out parsed) ? (int?)parsed : null;
        }

        public static float GetFloat(Dictionary<string, object> args, string key, float defaultValue = 0f)
        {
            if (args == null) return defaultValue;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return defaultValue;
            float parsed;
            if (TryToFloat(val, out parsed)) return parsed;
            return defaultValue;
        }

        public static float? GetNullableFloat(Dictionary<string, object> args, string key)
        {
            if (args == null) return null;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return null;
            float parsed;
            return TryToFloat(val, out parsed) ? (float?)parsed : null;
        }

        public static bool GetBool(Dictionary<string, object> args, string key, bool defaultValue = false)
        {
            if (args == null) return defaultValue;
            object val;
            if (!args.TryGetValue(key, out val) || val == null) return defaultValue;
            if (val is bool) return (bool)val;
            bool parsed;
            if (bool.TryParse(val.ToString(), out parsed)) return parsed;
            return defaultValue;
        }

        public static bool TryToFloat(object val, out float result)
        {
            result = 0f;
            if (val == null) return false;
            if (val is float) { result = (float)val; return true; }
            if (val is double) { result = (float)(double)val; return true; }
            if (val is long) { result = (long)val; return true; }
            if (val is int) { result = (int)val; return true; }
            return float.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
        }

        public static bool TryToInt(object val, out int result)
        {
            result = 0;
            if (val == null) return false;
            if (val is int) { result = (int)val; return true; }
            if (val is long) { result = (int)(long)val; return true; }
            if (val is double) { result = (int)Math.Round((double)val); return true; }
            return int.TryParse(val.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        public static bool TryParseColor(object raw, out Color color)
        {
            color = Color.white;
            if (raw == null) return false;

            string hex = raw as string;
            if (hex != null)
            {
                hex = hex.Trim();
                if (!hex.StartsWith("#")) hex = "#" + hex;
                return ColorUtility.TryParseHtmlString(hex, out color);
            }

            var arr = raw as List<object>;
            if (arr != null && (arr.Count == 3 || arr.Count == 4))
            {
                float r, g, b, a = 1f;
                if (TryToFloat(arr[0], out r) && TryToFloat(arr[1], out g) && TryToFloat(arr[2], out b))
                {
                    if (arr.Count == 4 && !TryToFloat(arr[3], out a)) return false;
                    // Auto-normalize 0..255 if any channel > 1.0 and <= 255.0 (keep HDR values if explicitly float)
                    color = new Color(r, g, b, a);
                    return true;
                }
                return false;
            }

            var obj = raw as Dictionary<string, object>;
            if (obj != null)
            {
                float r = GetFloat(obj, "r", float.NaN);
                float g = GetFloat(obj, "g", float.NaN);
                float b = GetFloat(obj, "b", float.NaN);
                float a = GetFloat(obj, "a", 1f);
                if (!float.IsNaN(r) && !float.IsNaN(g) && !float.IsNaN(b))
                {
                    color = new Color(r, g, b, a);
                    return true;
                }
            }

            return false;
        }

        public static bool TryParseVector4(object raw, out Vector4 vec)
        {
            vec = Vector4.zero;
            if (raw == null) return false;

            var arr = raw as List<object>;
            if (arr != null && arr.Count >= 2 && arr.Count <= 4)
            {
                float x = 0f, y = 0f, z = 0f, w = 0f;
                if (!TryToFloat(arr[0], out x) || !TryToFloat(arr[1], out y)) return false;
                if (arr.Count >= 3 && !TryToFloat(arr[2], out z)) return false;
                if (arr.Count >= 4 && !TryToFloat(arr[3], out w)) return false;
                vec = new Vector4(x, y, z, w);
                return true;
            }

            var obj = raw as Dictionary<string, object>;
            if (obj != null)
            {
                vec = new Vector4(
                    GetFloat(obj, "x", 0f),
                    GetFloat(obj, "y", 0f),
                    GetFloat(obj, "z", 0f),
                    GetFloat(obj, "w", 0f));
                return true;
            }
            return false;
        }

        public static bool TryParseVector3(object raw, out Vector3 vec)
        {
            vec = Vector3.zero;
            var arr = raw as List<object>;
            if (arr != null && arr.Count == 3)
            {
                float x, y, z;
                if (TryToFloat(arr[0], out x) && TryToFloat(arr[1], out y) && TryToFloat(arr[2], out z))
                {
                    vec = new Vector3(x, y, z);
                    return true;
                }
            }
            var obj = raw as Dictionary<string, object>;
            if (obj != null)
            {
                vec = new Vector3(GetFloat(obj, "x", 0f), GetFloat(obj, "y", 0f), GetFloat(obj, "z", 0f));
                return true;
            }
            return false;
        }

        public static bool TryParseVector2(object raw, out Vector2 vec)
        {
            vec = Vector2.zero;
            var arr = raw as List<object>;
            if (arr != null && arr.Count == 2)
            {
                float x, y;
                if (TryToFloat(arr[0], out x) && TryToFloat(arr[1], out y))
                {
                    vec = new Vector2(x, y);
                    return true;
                }
            }
            var obj = raw as Dictionary<string, object>;
            if (obj != null)
            {
                vec = new Vector2(GetFloat(obj, "x", 0f), GetFloat(obj, "y", 0f));
                return true;
            }
            return false;
        }

        public static Dictionary<string, object> ColorToJson(Color c)
        {
            var d = new Dictionary<string, object>();
            d["r"] = (float)Math.Round(c.r, 4);
            d["g"] = (float)Math.Round(c.g, 4);
            d["b"] = (float)Math.Round(c.b, 4);
            d["a"] = (float)Math.Round(c.a, 4);
            d["hex"] = "#" + ColorUtility.ToHtmlStringRGBA(c);
            return d;
        }
    }
}
