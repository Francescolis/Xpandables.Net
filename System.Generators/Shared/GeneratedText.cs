/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
namespace System.Generators;

/// <summary>The line endings of every generated file: CRLF, whatever the raw literals of the generator were checked out
/// with and whatever <c>AppendLine</c> writes on the build machine.</summary>
internal static class GeneratedText
{
	public static string Crlf(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");
}
