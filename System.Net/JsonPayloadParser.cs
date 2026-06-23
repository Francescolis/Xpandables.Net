using System.Text.Json;

namespace System;

internal static class JsonPayloadParser
{
    public static bool TryGetJsonPayload(string message, out string payload)
    {
        ReadOnlySpan<char> trimmed = message.AsSpan().Trim();
        if (trimmed.Length == 0)
        {
            payload = string.Empty;
            return false;
        }

        char first = trimmed[0];
        if (first is '{' or '[')
        {
            payload = trimmed.ToString();
            return true;
        }

        for (int i = 0; i < message.Length; i++)
        {
            char current = message[i];
            if (current is not '{' and not '[')
            {
                continue;
            }

            if (TryExtractBalancedJsonSegment(message, i, out payload))
            {
                return true;
            }
        }

        payload = string.Empty;
        return false;
    }

    public static bool TryExtractBalancedJsonSegment(string message, int startIndex, out string payload)
    {
        payload = string.Empty;
        if (startIndex < 0 || startIndex >= message.Length)
        {
            return false;
        }

        var delimiters = new Stack<char>();
        bool inString = false;
        bool isEscaped = false;

        for (int i = startIndex; i < message.Length; i++)
        {
            char current = message[i];

            if (inString)
            {
                if (isEscaped)
                {
                    isEscaped = false;
                    continue;
                }

                if (current == '\\')
                {
                    isEscaped = true;
                    continue;
                }

                if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (current == '"')
            {
                inString = true;
                continue;
            }

            if (current is '{' or '[')
            {
                delimiters.Push(current);
                continue;
            }

            if (current is '}' or ']')
            {
                if (delimiters.Count == 0)
                {
                    return false;
                }

                char opening = delimiters.Pop();
                if ((current == '}' && opening != '{') || (current == ']' && opening != '['))
                {
                    return false;
                }

                if (delimiters.Count == 0)
                {
                    payload = message[startIndex..(i + 1)];
                    return true;
                }
            }
        }

        return false;
    }

    public static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
