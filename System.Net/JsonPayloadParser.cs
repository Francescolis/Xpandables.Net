namespace System;

internal static class JsonPayloadParser
{
	/// <summary>
	/// The message when it starts with <c>{</c> or <c>[</c>; otherwise the first balanced <c>{...}</c> or <c>[...]</c>
	/// segment of it: the one of the earliest start whose delimiters close in order, strings skipped.
	/// </summary>
	/// <remarks>One pass over the message, every candidate start at once: the open delimiters of the candidates still
	/// running are on one stack. A closing delimiter that matches closes the latest candidate; one that does not match
	/// ends every running candidate. A <c>{</c> or <c>[</c> inside a string of a running candidate is not a candidate.</remarks>
	public static bool TryGetJsonPayload(string message, out string payload)
	{
		ReadOnlySpan<char> trimmed = message.AsSpan().Trim();
		if (trimmed.Length == 0)
		{
			payload = string.Empty;
			return false;
		}

		if (trimmed[0] is '{' or '[')
		{
			// The message itself when nothing was trimmed: no copy.
			payload = trimmed.Length == message.Length ? message : trimmed.ToString();
			return true;
		}

		Stack<(char Delimiter, int Start)>? open = null;
		Range closed = default;
		bool hasClosed = false;
		bool inString = false;
		bool isEscaped = false;

		for (int i = 0; i < message.Length; i++)
		{
			char current = message[i];

			if (inString)
			{
				if (isEscaped)
				{
					isEscaped = false;
				}
				else if (current == '\\')
				{
					isEscaped = true;
				}
				else if (current == '"')
				{
					inString = false;
				}

				continue;
			}

			switch (current)
			{
				// A string only inside a candidate: before any, a quote is text.
				case '"' when open is { Count: > 0 }:
					inString = true;
					break;

				case '{' or '[':
					(open ??= new()).Push((current, i));
					break;

				case '}' or ']' when open is { Count: > 0 }:
					(char opening, int start) = open.Pop();
					if ((current == '}') != (opening == '{'))
					{
						// Every running candidate fails here: the earliest one closed before wins, if any.
						if (hasClosed)
						{
							payload = message[closed];
							return true;
						}

						open.Clear();
						break;
					}

					if (open.Count == 0)
					{
						payload = message[start..(i + 1)];
						return true;
					}

					// Closed inside a candidate still running, which wins if it closes: kept in case it does not.
					if (!hasClosed || start < closed.Start.Value)
					{
						closed = start..(i + 1);
						hasClosed = true;
					}

					break;
			}
		}

		payload = hasClosed ? message[closed] : string.Empty;
		return hasClosed;
	}
}
