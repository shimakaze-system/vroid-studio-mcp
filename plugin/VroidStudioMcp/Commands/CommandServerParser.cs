using System;
using System.Collections.Generic;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# parsing helpers for the raw TCP line protocol (unit-testable without Unity/BepInEx).</summary>
public static class CommandServerParser
{
    /// <summary>Normalize line input: turn tabs into spaces and drop other control characters while
    /// preserving the full Unicode range.</summary>
    public static string Clean(string line)
    {
        if (string.IsNullOrEmpty(line)) return "";
        var chars = new char[line.Length];
        int n = 0;
        foreach (var c in line)
        {
            if (c == '\t') chars[n++] = ' ';
            else if (!char.IsControl(c)) chars[n++] = c;
        }
        return new string(chars, 0, n).Trim();
    }

    /// <summary>Split a text command line into tokens, preserving empty quoted strings ("") and
    /// unescaping \" and \\ inside quotes.</summary>
    public static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(line)) return tokens;
        var sb = new System.Text.StringBuilder();
        bool quoted = false;
        bool hasToken = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted && c == '\\' && i + 1 < line.Length)
            {
                var next = line[i + 1];
                if (next == '"' || next == '\\')
                {
                    sb.Append(next);
                    hasToken = true;
                    i++;
                    continue;
                }
            }
            if (c == '"')
            {
                quoted = !quoted;
                hasToken = true;
                continue;
            }
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (hasToken)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                    hasToken = false;
                }
                continue;
            }
            sb.Append(c);
            hasToken = true;
        }
        if (hasToken) tokens.Add(sb.ToString());
        return tokens;
    }

    /// <summary>Safely read a JSON-RPC id (string, int64, double, or null) without throwing on
    /// unexpected element kinds.</summary>
    public static object ReadId(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number => el.TryGetInt64(out var l) ? (object)l : el.GetDouble(),
        JsonValueKind.String => el.GetString(),
        _ => null,
    };

    public static bool TryReadId(JsonElement obj, out object id)
    {
        id = null;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("id", out var idEl))
            return false;
        id = ReadId(idEl);
        return true;
    }

    public static string ArgValue(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => null,
        _ => v.GetRawText(),
    };

    public static string[] ReadParams(JsonElement obj)
    {
        var args = new List<string>();
        if (obj.ValueKind != JsonValueKind.Object) return args.ToArray();
        JsonElement p;
        // Accept both keys: TCP historically used "params"; the MCP batch uses "args".
        if (!obj.TryGetProperty("params", out p) && !obj.TryGetProperty("args", out p)) return args.ToArray();
        if (p.ValueKind == JsonValueKind.Array)
            foreach (var item in p.EnumerateArray()) args.Add(ArgValue(item));
        else if (p.ValueKind == JsonValueKind.Object)
            foreach (var prop in p.EnumerateObject()) args.Add(ArgValue(prop.Value));
        return args.ToArray();
    }
}
