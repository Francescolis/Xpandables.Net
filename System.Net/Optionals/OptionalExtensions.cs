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

namespace System.Optionals;

/// <summary>
/// Provides extension methods for optional types.
/// </summary>
public static class OptionalExtensions
{
	/// <summary>
	/// Converts a nullable value to an <see cref="Optional{T}"/>.
	/// </summary>
	/// <returns>An <see cref="Optional{T}"/> with the specified value if it 
	/// is not null; otherwise, an empty <see cref="Optional{T}"/>.</returns>
	public static Optional<T> ToOptional<T>(this T? value) => value is not null ? Optional.Some(value) : Optional.Empty<T>();

	/// <summary>
	/// Safely tries to get the value from the optional.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="value">When this method returns, contains the value if present; otherwise, the default value.</param>
	/// <returns>true if the optional has a value; otherwise, false.</returns>
	public static bool TryGetValue<T>(this Optional<T> optional, [MaybeNullWhen(false)] out T value)
	{
		if (optional.IsNotEmpty)
		{
			value = optional.Value;
			return true;
		}

		value = default;
		return false;
	}

	/// <summary>
	/// Filters the optional value based on a predicate.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="predicate">The predicate to apply to the value.</param>
	/// <returns>The original optional if the predicate is true, otherwise 
	/// an empty optional.</returns>
	public static Optional<T> Where<T>(this Optional<T> optional, Func<T, bool> predicate)
	{
		ArgumentNullException.ThrowIfNull(predicate);

		return optional.IsNotEmpty && predicate(optional.Value)
			? optional
			: Optional.Empty<T>();
	}

	/// <summary>
	/// Projects the value of the optional to a new form.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>An optional containing the transformed value.</returns>
	// ReSharper disable once MemberCanBePrivate.Global
	public static Optional<TU> Select<T, TU>(this Optional<T> optional, Func<T, TU> selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		return optional.Bind(selector);
	}

	/// <summary>
	/// Projects the value of the optional to a new form using a specified function.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>An optional containing the transformed value.</returns>
	// ReSharper disable once MemberCanBePrivate.Global
	public static Optional<TU> SelectMany<T, TU>(this Optional<T> optional, Func<T, Optional<TU>> selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		return optional.Bind(selector);
	}

	/// <summary>
	/// Projects the value of the optional to a new form using a specified 
	/// function and a result selector.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TR">The type of the intermediate result.</typeparam>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <param name="resultSelector">A transform function to apply to the 
	/// intermediate result.</param>
	/// <returns>An optional containing the transformed value.</returns>
	public static Optional<TU> SelectMany<T, TR, TU>(this Optional<T> optional, Func<T, Optional<TR>> selector, Func<T, TR, TU> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentNullException.ThrowIfNull(resultSelector);

		return optional
			.SelectMany(x =>
				selector(x).Select(y =>
					resultSelector(x, y)));
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<TU>> SelectAsync<T, TU>(this ValueTask<Optional<T>> optional, Func<T, Task<TU>> selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		return optional.IsCompletedSuccessfully
			? optional.Result.BindAsync(selector)
			: AwaitThenAsync(optional, selector, static (o, a) => o.BindAsync(a));
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	public static ValueTask<Optional<TU>> SelectAsync<T, TU>(this Task<Optional<T>> optional, Func<T, Task<TU>> selector)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).SelectAsync(selector);
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<TU>> SelectManyAsync<T, TU>(this ValueTask<Optional<T>> optional, Func<T, Task<Optional<TU>>> selector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		return optional.IsCompletedSuccessfully
			? optional.Result.BindAsync(selector)
			: AwaitThenAsync(optional, selector, static (o, a) => o.BindAsync(a));
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	public static ValueTask<Optional<TU>> SelectManyAsync<T, TU>(this Task<Optional<T>> optional, Func<T, Task<Optional<TU>>> selector)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).SelectManyAsync(selector);
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously using a
	/// specified function and a result selector.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TR">The type of the intermediate result.</typeparam>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <param name="resultSelector">A transform function to apply to the 
	/// intermediate result.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<TU>> SelectManyAsync<T, TR, TU>(this ValueTask<Optional<T>> optional, Func<T, Task<Optional<TR>>> selector, Func<T, TR, Task<TU>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(selector);
		ArgumentNullException.ThrowIfNull(resultSelector);
		return optional.IsCompletedSuccessfully
			? optional.Result.BindAsync(x => selector(x).BindAsync(y => resultSelector(x, y)).AsTask())
			: AwaitThenAsync(optional, (selector, resultSelector), static (o, a) => o.BindAsync(x => a.selector(x).BindAsync(y => a.resultSelector(x, y)).AsTask()));
	}

	/// <summary>
	/// Projects the value of the optional to a new form asynchronously using a
	/// specified function and a result selector.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TR">The type of the intermediate result.</typeparam>
	/// <typeparam name="TU">The type of the result.</typeparam>
	/// <param name="selector">A transform function to apply to the value.</param>
	/// <param name="resultSelector">A transform function to apply to the 
	/// intermediate result.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains an optional containing the transformed value.</returns>
	public static ValueTask<Optional<TU>> SelectManyAsync<T, TR, TU>(this Task<Optional<T>> optional, Func<T, Task<Optional<TR>>> selector, Func<T, TR, Task<TU>> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).SelectManyAsync(selector, resultSelector);
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> MapAsync<T>(this ValueTask<Optional<T>> optional, Func<T, Task<T>> some)
	{
		ArgumentNullException.ThrowIfNull(some);
		return optional.IsCompletedSuccessfully
			? optional.Result.MapAsync(some)
			: AwaitThenAsync(optional, some, static (o, a) => o.MapAsync(a));
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	public static ValueTask<Optional<T>> MapAsync<T>(this Task<Optional<T>> optional, Func<T, Task<T>> some)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).MapAsync(some);
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> MapAsync<T>(this ValueTask<Optional<T>> optional, Func<T, Task<Optional<T>>> some)
	{
		ArgumentNullException.ThrowIfNull(some);
		return optional.IsCompletedSuccessfully
			? optional.Result.MapAsync(some)
			: AwaitThenAsync(optional, some, static (o, a) => o.MapAsync(a));
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	public static ValueTask<Optional<T>> MapAsync<T>(this Task<Optional<T>> optional, Func<T, Task<Optional<T>>> some)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).MapAsync(some);
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> MapAsync<T>(this ValueTask<Optional<T>> optional, Func<T, Task> some)
	{
		ArgumentNullException.ThrowIfNull(some);
		return optional.IsCompletedSuccessfully
			? optional.Result.MapAsync(some)
			: AwaitThenAsync(optional, some, static (o, a) => o.MapAsync(a));
	}

	/// <summary>
	/// Asynchronously maps the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the mapped optional value.</returns>
	public static ValueTask<Optional<T>> MapAsync<T>(this Task<Optional<T>> optional, Func<T, Task> some)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).MapAsync(some);
	}

	/// <summary>
	/// Asynchronously binds the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result value.</typeparam>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the bound optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<TU>> BindAsync<T, TU>(this ValueTask<Optional<T>> optional, Func<T, Task<TU>> some)
	{
		ArgumentNullException.ThrowIfNull(some);
		return optional.IsCompletedSuccessfully
			? optional.Result.BindAsync(some)
			: AwaitThenAsync(optional, some, static (o, a) => o.BindAsync(a));
	}

	/// <summary>
	/// Asynchronously binds the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result value.</typeparam>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the bound optional value.</returns>
	public static ValueTask<Optional<TU>> BindAsync<T, TU>(this Task<Optional<T>> optional, Func<T, Task<TU>> some)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).BindAsync(some);
	}

	/// <summary>
	/// Asynchronously binds the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result value.</typeparam>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the bound optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<TU>> BindAsync<T, TU>(this ValueTask<Optional<T>> optional, Func<T, Task<Optional<TU>>> some)
	{
		ArgumentNullException.ThrowIfNull(some);
		return optional.IsCompletedSuccessfully
			? optional.Result.BindAsync(some)
			: AwaitThenAsync(optional, some, static (o, a) => o.BindAsync(a));
	}

	/// <summary>
	/// Asynchronously binds the value of the optional if it is present.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <typeparam name="TU">The type of the result value.</typeparam>
	/// <param name="some">The function to apply if the value is present.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the bound optional value.</returns>
	public static ValueTask<Optional<TU>> BindAsync<T, TU>(this Task<Optional<T>> optional, Func<T, Task<Optional<TU>>> some)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).BindAsync(some);
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this ValueTask<Optional<T>> optional, Func<Task<T>> empty)
	{
		ArgumentNullException.ThrowIfNull(empty);
		return optional.IsCompletedSuccessfully
			? optional.Result.EmptyAsync(empty)
			: AwaitThenAsync(optional, empty, static (o, a) => o.EmptyAsync(a));
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this Task<Optional<T>> optional, Func<Task<T>> empty)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).EmptyAsync(empty);
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this ValueTask<Optional<T>> optional, Func<Task<Optional<T>>> empty)
	{
		ArgumentNullException.ThrowIfNull(empty);
		return optional.IsCompletedSuccessfully
			? optional.Result.EmptyAsync(empty)
			: AwaitThenAsync(optional, empty, static (o, a) => o.EmptyAsync(a));
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this Task<Optional<T>> optional, Func<Task<Optional<T>>> empty)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).EmptyAsync(empty);
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	/// <remarks>Continued at once when the optional is already there.</remarks>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this ValueTask<Optional<T>> optional, Func<Task> empty)
	{
		ArgumentNullException.ThrowIfNull(empty);
		return optional.IsCompletedSuccessfully
			? optional.Result.EmptyAsync(empty)
			: AwaitThenAsync(optional, empty, static (o, a) => o.EmptyAsync(a));
	}

	/// <summary>
	/// Asynchronously handles the empty state of the optional if it is empty.
	/// </summary>
	/// <typeparam name="T">The type of the value.</typeparam>
	/// <param name="optional">The optional value.</param>
	/// <param name="empty">The function to apply if the value is empty.</param>
	/// <returns>A task that represents the asynchronous operation. 
	/// The task result contains the optional value.</returns>
	public static ValueTask<Optional<T>> EmptyAsync<T>(this Task<Optional<T>> optional, Func<Task> empty)
	{
		ArgumentNullException.ThrowIfNull(optional);
		return new ValueTask<Optional<T>>(optional).EmptyAsync(empty);
	}

	// The optional of a task not yet completed, awaited, then continued.
	private static async ValueTask<Optional<TU>> AwaitThenAsync<T, TArgument, TU>(
		ValueTask<Optional<T>> optional, TArgument argument, Func<Optional<T>, TArgument, ValueTask<Optional<TU>>> next) =>
		await next(await optional.ConfigureAwait(false), argument).ConfigureAwait(false);
}
