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
using System.Diagnostics.CodeAnalysis;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// The base of the validators Xpandables.Generators writes for the DataAnnotations rules of a type: they run first, and
/// when they report errors, <see cref="CompositeValidator{TArgument}"/> runs only the validators marked
/// <see cref="RunsAfterFailedAttributesAttribute"/>.
/// </summary>
/// <typeparam name="TArgument">The validated type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class AttributeValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : Validator<TArgument>
	where TArgument : class, IRequiresValidation
{
	/// <summary>The attribute rules run first, as <c>Validator.TryValidateObject</c>'s callers expect, whatever the order in
	/// which the validators were registered.</summary>
	public sealed override int Order => int.MinValue;

	/// <summary>Whether <paramref name="validator"/> runs when this validator reported errors: it is marked
	/// <see cref="RunsAfterFailedAttributesAttribute"/>. The generated code overrides it with type tests.</summary>
	/// <param name="validator">A validator of the same type, registered after this one.</param>
	/// <returns><see langword="true"/> when <paramref name="validator"/> runs after failed attributes.</returns>
	protected internal virtual bool RunsAfterFailure(IValidator<TArgument> validator) => false;
}
