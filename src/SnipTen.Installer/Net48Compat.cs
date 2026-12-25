using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace SnipTen.Installer
{
internal static class Net48Compat
{
    static Net48Compat()
    {
        EnsureTls12();
    }

    public static void EnsureTls12()
    {
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }
        catch { }
    }

    public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
    public static double Clamp(double value, double min, double max) => value < min ? min : (value > max ? max : value);

    public static string CurrentExePath
    {
        get
        {
            try
            {
                using var proc = Process.GetCurrentProcess();
                string? fn = proc.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(fn)) return fn!;
            }
            catch { }
            return Assembly.GetExecutingAssembly().Location;
        }
    }

    public static void MoveOverwrite(string sourcePath, string destPath)
    {
        if (File.Exists(destPath))
            File.Delete(destPath);
        File.Move(sourcePath, destPath);
    }

    public static string ComputeSha256Hex(string filePath)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(filePath);
        return BytesToLowerHex(sha.ComputeHash(fs));
    }

    public static string ComputeSha512Hex(string filePath)
    {
        using var sha = SHA512.Create();
        using var fs = File.OpenRead(filePath);
        return BytesToLowerHex(sha.ComputeHash(fs));
    }

    public static string BytesToLowerHex(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes)
            sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static bool FixedTimeEqualsHex(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        string al = a!.Trim().ToLowerInvariant();
        string bl = b!.Trim().ToLowerInvariant();
        if (al.Length != bl.Length) return false;
        int diff = 0;
        for (int i = 0; i < al.Length; i++)
            diff |= al[i] ^ bl[i];
        return diff == 0;
    }

    // ==================== PURE ZERO-DEPENDENCY RFC-8259 JSON PARSER & PRETTY WRITER ====================

    public static object? ParseJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var p = new JsonParser(json);
        return p.ParseValue();
    }

    public static Dictionary<string, object?>? ParseJsonObject(string json) =>
        ParseJson(json) as Dictionary<string, object?>;

    public static Dictionary<string, object?> DeepCloneObject(Dictionary<string, object?> source)
    {
        string raw = SerializePrettyJson(source);
        return ParseJsonObject(raw) ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    public static bool TryGetString(Dictionary<string, object?> obj, string key, out string value)
    {
        value = "";
        if (obj.TryGetValue(key, out var raw) && raw is string s)
        {
            value = s;
            return true;
        }
        return false;
    }

    public static bool TryGetBool(Dictionary<string, object?> obj, string key, out bool value)
    {
        value = false;
        if (!obj.TryGetValue(key, out var raw) || raw == null) return false;
        if (raw is bool b) { value = b; return true; }
        if (raw is string s && bool.TryParse(s, out bool parsed)) { value = parsed; return true; }
        return false;
    }

    public static bool TryGetInt(Dictionary<string, object?> obj, string key, out int value)
    {
        value = 0;
        if (!obj.TryGetValue(key, out var raw) || raw == null) return false;
        try
        {
            if (raw is int i) { value = i; return true; }
            if (raw is long l) { value = (int)l; return true; }
            if (raw is double d) { value = (int)Math.Round(d); return true; }
            if (raw is decimal dec) { value = (int)dec; return true; }
            if (raw is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) { value = p; return true; }
        }
        catch { }
        return false;
    }

    public static string SerializePrettyJson(object? value)
    {
        var sb = new StringBuilder(512);
        WritePrettyJsonValue(sb, value, 0);
        return sb.ToString();
    }

    private static void WritePrettyJsonValue(StringBuilder sb, object? value, int indent)
    {
        if (value == null) { sb.Append("null"); return; }
        if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
        if (value is string s) { AppendEscapedString(sb, s); return; }
        if (value is int or long or short or byte)
        {
            sb.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (value is double d)
        {
            sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "0" : d.ToString("G17", CultureInfo.InvariantCulture));
            return;
        }
        if (value is float f)
        {
            sb.Append(float.IsNaN(f) || float.IsInfinity(f) ? "0" : f.ToString("G9", CultureInfo.InvariantCulture));
            return;
        }
        if (value is decimal dec)
        {
            sb.Append(dec.ToString(CultureInfo.InvariantCulture));
            return;
        }
        if (value is IDictionary<string, object?> dict)
        {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append("{\n");
            int idx = 0;
            foreach (var kv in dict)
            {
                AppendIndent(sb, indent + 2);
                AppendEscapedString(sb, kv.Key);
                sb.Append(": ");
                WritePrettyJsonValue(sb, kv.Value, indent + 2);
                if (++idx < dict.Count) sb.Append(',');
                sb.Append('\n');
            }
            AppendIndent(sb, indent);
            sb.Append('}');
            return;
        }
        if (value is System.Collections.IEnumerable seq)
        {
            var items = new List<object?>();
            foreach (var it in seq) items.Add(it);
            if (items.Count == 0) { sb.Append("[]"); return; }
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                AppendIndent(sb, indent + 2);
                WritePrettyJsonValue(sb, items[i], indent + 2);
                if (i + 1 < items.Count) sb.Append(',');
                sb.Append('\n');
            }
            AppendIndent(sb, indent);
            sb.Append(']');
            return;
        }

        AppendEscapedString(sb, value.ToString() ?? "");
    }

    private static void AppendEscapedString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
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
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private static void AppendIndent(StringBuilder sb, int spaces)
    {
        for (int i = 0; i < spaces; i++) sb.Append(' ');
    }

    private sealed class JsonParser
    {
        private readonly string _s;
        private int _i;

        public JsonParser(string s)
        {
            _s = s;
            if (_s.Length > 0 && _s[0] == '\uFEFF') _i = 1; // Skip UTF-8 BOM if present
        }

        public object? ParseValue()
        {
            SkipWs();
            if (_i >= _s.Length) return null;
            char c = _s[_i];
            return c switch
            {
                '{' => ParseObject(),
                '[' => ParseArray(),
                '"' => ParseString(),
                't' => ParseLiteral("true", true),
                'f' => ParseLiteral("false", false),
                'n' => ParseLiteral("null", null),
                _ => ParseNumber()
            };
        }

        private Dictionary<string, object?> ParseObject()
        {
            _i++; // '{'
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            SkipWs();
            if (_i < _s.Length && _s[_i] == '}') { _i++; return dict; }
            while (_i < _s.Length)
            {
                SkipWs();
                string key = ParseString();
                SkipWs();
                if (_i >= _s.Length || _s[_i] != ':') throw new FormatException("Expected ':' in JSON object.");
                _i++;
                object? val = ParseValue();
                dict[key] = val;
                SkipWs();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == '}') { _i++; return dict; }
                throw new FormatException("Expected ',' or '}' in JSON object.");
            }
            throw new FormatException("Unterminated JSON object.");
        }

        private object?[] ParseArray()
        {
            _i++; // '['
            var list = new List<object?>();
            SkipWs();
            if (_i < _s.Length && _s[_i] == ']') { _i++; return list.ToArray(); }
            while (_i < _s.Length)
            {
                list.Add(ParseValue());
                SkipWs();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == ']') { _i++; return list.ToArray(); }
                throw new FormatException("Expected ',' or ']' in JSON array.");
            }
            throw new FormatException("Unterminated JSON array.");
        }

        private string ParseString()
        {
            if (_i >= _s.Length || _s[_i] != '"') throw new FormatException("Expected '\"' in JSON string.");
            _i++;
            var sb = new StringBuilder();
            while (_i < _s.Length)
            {
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (_i >= _s.Length) throw new FormatException("Unterminated escape in JSON string.");
                    char e = _s[_i++];
                    switch (e)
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
                            if (_i + 4 > _s.Length) throw new FormatException("Invalid \\u escape.");
                            sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
                else sb.Append(c);
            }
            throw new FormatException("Unterminated JSON string.");
        }

        private object? ParseLiteral(string expected, object? result)
        {
            if (_i + expected.Length <= _s.Length && string.CompareOrdinal(_s, _i, expected, 0, expected.Length) == 0)
            {
                _i += expected.Length;
                return result;
            }
            throw new FormatException($"Expected '{expected}' in JSON.");
        }

        private object ParseNumber()
        {
            int start = _i;
            bool isFloat = false;
            if (_i < _s.Length && _s[_i] == '-') _i++;
            while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            if (_i < _s.Length && _s[_i] == '.')
            {
                isFloat = true;
                _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            }
            if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
            {
                isFloat = true;
                _i++;
                if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
            }
            string num = _s.Substring(start, _i - start);
            if (!isFloat && long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv))
                return lv is >= int.MinValue and <= int.MaxValue ? (object)(int)lv : lv;
            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv))
                return dv;
            throw new FormatException($"Invalid JSON number '{num}'.");
        }

        private void SkipWs()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }
    }
}
}
