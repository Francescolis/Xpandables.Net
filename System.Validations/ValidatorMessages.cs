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
using System.Text;

namespace System.ComponentModel.DataAnnotations;

/// <summary>The configuration error raised when an <see cref="IRequiresValidation"/> type has no validator.</summary>
internal static class ValidatorMessages
{
	/// <summary>The message naming the registration to add, the type written as in C# (<c>Order&lt;Int32&gt;</c>).</summary>
	internal static string Missing(Type type) =>
		$"No validator is registered for '{type.FullName}', which implements {nameof(IRequiresValidation)}: register a validator " +
		$"for it, for example services.AddXValidator<{CSharpName(type)}, {BaseName(type)}Validator>(), or the generated " +
		"services.AddX{Assembly}Validators() (a validator registered as a plain IValidator<T> service is not found).";

	private static string BaseName(Type type) =>
		type.Name.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0 ? type.Name[..tick] : type.Name;

	private static string CSharpName(Type type)
	{
		if (!type.IsGenericType)
		{
			return type.Name;
		}

		StringBuilder name = new(BaseName(type));
		_ = name.Append('<');
		Type[] arguments = type.GetGenericArguments();
		for (int i = 0; i < arguments.Length; i++)
		{
			_ = name.Append(i == 0 ? string.Empty : ", ").Append(CSharpName(arguments[i]));
		}

		return name.Append('>').ToString();
	}
}
