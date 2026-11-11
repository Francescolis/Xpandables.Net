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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Results;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>Options of the idempotency behavior.</summary>
public sealed class IdempotencyOptions
{
	/// <summary>The longest idempotency key accepted: 200 characters.</summary>
	public const int MaxKeyLength = 200;

	/// <summary>Gets or sets how long a stored response answers its key; 24 hours by default. Expired entries are
	/// removed by <see cref="IIdempotencyStore.PurgeExpiredAsync"/>.</summary>
	public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);
}

/// <summary>Refuses a non-positive <see cref="IdempotencyOptions.Retention"/>.</summary>
internal sealed class IdempotencyOptionsValidator : IValidateOptions<IdempotencyOptions>
{
	/// <inheritdoc/>
	public ValidateOptionsResult Validate(string? name, IdempotencyOptions options) =>
		options.Retention > TimeSpan.Zero
			? ValidateOptionsResult.Success
			: ValidateOptionsResult.Fail("IdempotencyOptions.Retention must be positive.");
}

/// <summary>
/// Commits an <see cref="IIdempotentRequest"/> at most once per key and scope: a key already answered returns the
/// stored response without running the handler; otherwise the handler runs and its response is stored in the same
/// transaction as its writes.
/// </summary>
/// <remarks>
/// <para>The behavior (order 15) opens the request's transaction — the unit-of-work behavior, inside it, joins it —
/// looks the key up in the request's <see cref="IIdempotentRequest.IdempotencyScope"/>, runs the rest of the pipeline,
/// stores the response with <see cref="IIdempotencyStore.SaveAsync"/> and commits. A failed <see cref="Result"/> (4xx
/// or 5xx) or an exception stores nothing and rolls back: the key can be retried. The pre-behaviors (order 35) run
/// inside that transaction: their writes commit or roll back with the handler's.</para>
/// <para>A concurrent duplicate runs its handler too: when its save, or its handler (a write of its own unique key),
/// fails and the key is then found, a request with the same key committed first: the transaction is rolled back and a
/// <see cref="ResultException"/> with 409 Conflict is thrown. Only its database writes are undone: keep other side
/// effects in the transaction, through the outbox.</para>
/// <para>The behavior owns the request's transaction: nothing begins one before it. Inside a transaction begun earlier
/// (a caller's), its own is a participant: a replay commits it, leaving the caller's committable; a failure dooms the
/// caller's, in which the key cannot be read again (PostgreSQL refuses any command in a failed transaction), so it
/// propagates as is, without the 409.</para>
/// <para>A scope that is not <see langword="null"/> or 1 to 200 visible ASCII characters throws
/// <see cref="InvalidOperationException"/> before any transaction.</para>
/// <para>Entries are keyed by the request's <see cref="Type.ToString"/>: its full name, generic arguments by their full
/// names. A name longer than 400 characters or with a non-ASCII character throws
/// <see cref="InvalidOperationException"/> before any transaction.</para>
/// <para>The response is serialized with the <see cref="JsonTypeInfo{T}"/> of <typeparamref name="TResponse"/> from the
/// HTTP JSON options (<c>AddXJsonSerializerOptions</c>): under Native AOT the application's source-generated context
/// declares it, <c>[JsonSerializable(typeof(Result&lt;OrderId&gt;))]</c> for instance.</para>
/// <para>A key that is not 1 to 200 visible ASCII characters throws <see cref="ValidationException"/> (400).</para>
/// <para>Only a response the declared type replays exactly is stored: a response whose runtime type is not
/// <typeparamref name="TResponse"/> (a subtype), or a non-generic <see cref="Result"/> carrying a value, throws
/// <see cref="InvalidOperationException"/> and rolls back; declare <c>IRequest&lt;Result&lt;T&gt;&gt;</c> or the exact
/// response type.</para>
/// </remarks>
/// <typeparam name="TRequest">The request type.</typeparam>
/// <typeparam name="TResponse">The response type.</typeparam>
public sealed class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IIdempotentRequest, IRequiresDataUnitOfWork
{
	private readonly IDataUnitOfWork _unitOfWork;
	private readonly IIdempotencyStore _store;
	private readonly JsonSerializerOptions _json;
	private readonly TimeSpan _retention;
	private readonly TimeProvider _clock;

	/// <summary>Creates the behavior.</summary>
	/// <param name="unitOfWork">The request's unit of work: its transaction holds the handler's writes and the
	/// entry.</param>
	/// <param name="store">The idempotency store.</param>
	/// <param name="jsonOptions">The HTTP JSON options, whose serializer options serialize the response.</param>
	/// <param name="options">The idempotency options.</param>
	/// <param name="timeProvider">The clock of the entries; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	/// <exception cref="ArgumentNullException">An argument other than <paramref name="timeProvider"/> is
	/// <see langword="null"/>.</exception>
	public IdempotencyBehavior(
		IDataUnitOfWork unitOfWork,
		IIdempotencyStore store,
		IOptions<JsonOptions> jsonOptions,
		IOptions<IdempotencyOptions> options,
		TimeProvider? timeProvider = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(store);
		ArgumentNullException.ThrowIfNull(jsonOptions);
		ArgumentNullException.ThrowIfNull(options);

		_unitOfWork = unitOfWork;
		_store = store;
		_json = jsonOptions.Value.SerializerOptions;
		_retention = options.Value.Retention;
		_clock = timeProvider ?? TimeProvider.System;
	}

	/// <inheritdoc/>
	public ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(
			IdempotencyKeys.Require(request),
			IdempotencyKeys.Scope(request),
			nextHandler,
			cancellationToken);
	}

	private async ValueTask<TResponse> HandleCoreAsync(
		string key,
		string? scope,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		string name = IdempotencyKeys.Name<TRequest>();
		var typeInfo = (JsonTypeInfo<TResponse>)_json.GetTypeInfo(typeof(TResponse));
		bool owner = !_unitOfWork.HasActiveTransaction;

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			if (await _store.FindAsync(key, name, scope, cancellationToken).ConfigureAwait(false) is { } stored)
			{
				TResponse replay = stored.ResponseJson is { } json
					? JsonSerializer.Deserialize(json, typeInfo)!
					: throw new InvalidOperationException(
						$"The idempotency entry of the key '{key}' for '{name}' has no response to replay.");

				// A replay is a success: a participant disposed without a commit would doom the caller's transaction.
				await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
				return replay;
			}

			TResponse response;
			try
			{
				response = await nextHandler().ConfigureAwait(false);
			}
			catch (Exception exception) when (owner && exception is not OperationCanceledException)
			{
				await IdempotencyKeys
					.ThrowIfTakenAsync(_store, transaction, key, name, scope, exception, cancellationToken)
					.ConfigureAwait(false);
				throw;
			}

			if (response is Result { IsFailure: true })
			{
				return response;
			}

			IdempotencyKeys.EnsureReplayable<TRequest, TResponse>(response);

			DateTime now = _clock.GetUtcNow().UtcDateTime;
			IdempotencyEntry entry = new()
			{
				Key = key,
				RequestName = name,
				Scope = scope,
				StatusCode = response is Result result ? (int)result.StatusCode : 200,
				ResponseJson = JsonSerializer.Serialize(response, typeInfo),
				CreatedOn = now,
				ExpiresOn = now + _retention,
			};

			await IdempotencyKeys.SaveAsync(_store, transaction, owner, entry, cancellationToken).ConfigureAwait(false);
			await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
			return response;
		}
	}
}

/// <summary>
/// Commits an <see cref="IIdempotentRequest"/> without a response at most once per key and scope, as
/// <see cref="IdempotencyBehavior{TRequest, TResponse}"/> does; the stored entry has no response.
/// </summary>
/// <typeparam name="TRequest">The request type.</typeparam>
public sealed class IdempotencyBehavior<TRequest> : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, IIdempotentRequest, IRequiresDataUnitOfWork
{
	private readonly IDataUnitOfWork _unitOfWork;
	private readonly IIdempotencyStore _store;
	private readonly TimeSpan _retention;
	private readonly TimeProvider _clock;

	/// <summary>Creates the behavior.</summary>
	/// <param name="unitOfWork">The request's unit of work: its transaction holds the handler's writes and the
	/// entry.</param>
	/// <param name="store">The idempotency store.</param>
	/// <param name="options">The idempotency options.</param>
	/// <param name="timeProvider">The clock of the entries; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	/// <exception cref="ArgumentNullException">An argument other than <paramref name="timeProvider"/> is
	/// <see langword="null"/>.</exception>
	public IdempotencyBehavior(
		IDataUnitOfWork unitOfWork,
		IIdempotencyStore store,
		IOptions<IdempotencyOptions> options,
		TimeProvider? timeProvider = null)
	{
		ArgumentNullException.ThrowIfNull(unitOfWork);
		ArgumentNullException.ThrowIfNull(store);
		ArgumentNullException.ThrowIfNull(options);

		_unitOfWork = unitOfWork;
		_store = store;
		_retention = options.Value.Retention;
		_clock = timeProvider ?? TimeProvider.System;
	}

	/// <inheritdoc/>
	public ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return HandleCoreAsync(
			IdempotencyKeys.Require(request),
			IdempotencyKeys.Scope(request),
			nextHandler,
			cancellationToken);
	}

	private async ValueTask HandleCoreAsync(
		string key,
		string? scope,
		RequestHandler nextHandler,
		CancellationToken cancellationToken)
	{
		string name = IdempotencyKeys.Name<TRequest>();
		bool owner = !_unitOfWork.HasActiveTransaction;

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			if (await _store.FindAsync(key, name, scope, cancellationToken).ConfigureAwait(false) is not null)
			{
				// A replay is a success: a participant disposed without a commit would doom the caller's transaction.
				await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
				return;
			}

			try
			{
				await nextHandler().ConfigureAwait(false);
			}
			catch (Exception exception) when (owner && exception is not OperationCanceledException)
			{
				await IdempotencyKeys
					.ThrowIfTakenAsync(_store, transaction, key, name, scope, exception, cancellationToken)
					.ConfigureAwait(false);
				throw;
			}

			DateTime now = _clock.GetUtcNow().UtcDateTime;
			IdempotencyEntry entry = new()
			{
				Key = key,
				RequestName = name,
				Scope = scope,
				StatusCode = 200,
				CreatedOn = now,
				ExpiresOn = now + _retention,
			};

			await IdempotencyKeys.SaveAsync(_store, transaction, owner, entry, cancellationToken).ConfigureAwait(false);
			await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
		}
	}
}

/// <summary>The key rules and the save shared by the idempotency behaviors and the endpoint filter.</summary>
internal static class IdempotencyKeys
{
	/// <summary>The request header the endpoint filter reads the key from.</summary>
	public const string Header = "Idempotency-Key";

	/// <summary>The longest request name an entry stores: the width of the <c>RequestName</c> column.</summary>
	public const int MaxRequestNameLength = 400;

	/// <summary>The message of an invalid key.</summary>
	public static readonly string InvalidMessage =
		$"The idempotency key must be 1 to {IdempotencyOptions.MaxKeyLength} visible ASCII characters.";

	/// <summary>Whether <paramref name="key"/> is 1 to 200 visible ASCII characters.</summary>
	public static bool IsValid([NotNullWhen(true)] string? key)
	{
		if (string.IsNullOrEmpty(key) || key.Length > IdempotencyOptions.MaxKeyLength)
		{
			return false;
		}

		foreach (char character in key)
		{
			if (character is < '!' or > '~')
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>Returns the request's key.</summary>
	/// <exception cref="ValidationException">The key is not 1 to 200 visible ASCII characters (400).</exception>
	public static string Require(IIdempotentRequest request) =>
		IsValid(request.IdempotencyKey) ? request.IdempotencyKey : throw new ValidationException(InvalidMessage);

	/// <summary>Returns the request's scope, which the application sets (a user or tenant id), not the
	/// client.</summary>
	/// <exception cref="InvalidOperationException">The scope is not <see langword="null"/> or 1 to 200 visible ASCII
	/// characters.</exception>
	public static string? Scope<TRequest>(TRequest request)
		where TRequest : IIdempotentRequest
	{
		string? scope = request.IdempotencyScope;
		return scope is null || IsValid(scope) ? scope : throw new InvalidOperationException(
			$"The idempotency scope of '{typeof(TRequest)}' must be null or 1 to {IdempotencyOptions.MaxKeyLength} " +
			"visible ASCII characters, as a key is.");
	}

	/// <summary>The name an entry records for <typeparamref name="TRequest"/>: its <see cref="Type.ToString"/>, the
	/// full name with generic arguments by their full names (no assembly versions).</summary>
	/// <exception cref="InvalidOperationException">The name is longer than 400 characters or not ASCII: the
	/// <c>RequestName</c> column cannot hold it.</exception>
	public static string Name<TRequest>() => Names<TRequest>.Value ?? throw new InvalidOperationException(
		$"The idempotent request '{typeof(TRequest)}' has a name longer than {MaxRequestNameLength} characters or " +
		"with a non-ASCII character, which an idempotency entry cannot record.");

	/// <summary>
	/// Throws when <paramref name="response"/> would not be replayed exactly: the <c>JsonTypeInfo</c> of
	/// <typeparamref name="TResponse"/> writes nothing a subtype adds, and a non-generic <see cref="Result"/> writes no
	/// value.
	/// </summary>
	/// <exception cref="InvalidOperationException">The response is a subtype of <typeparamref name="TResponse"/>, or a
	/// non-generic <see cref="Result"/> carrying a value.</exception>
	public static void EnsureReplayable<TRequest, TResponse>(TResponse response)
	{
		if (response is null)
		{
			return;
		}

		if (response.GetType() != typeof(TResponse))
		{
			throw new InvalidOperationException(
				$"The idempotent request '{Name<TRequest>()}' returned a '{response.GetType()}', which its " +
				$"declared response '{typeof(TResponse)}' cannot replay: declare IRequest<Result<T>> or the exact " +
				"response type.");
		}

		if (typeof(TResponse) == typeof(Result) && ((Result)(object)response).GetObjectValue() is not null)
		{
			throw new InvalidOperationException(
				$"The idempotent request '{Name<TRequest>()}' returned a Result carrying a value, which a " +
				"non-generic Result cannot replay: declare IRequest<Result<T>>.");
		}
	}

	/// <summary>
	/// Saves <paramref name="entry"/>. A save that fails while the key turns out to be taken — a concurrent duplicate
	/// committed first — rolls back and becomes 409 Conflict; any other failure propagates, as does every failure in
	/// a transaction the behavior does not own (<paramref name="owner"/> false): the key cannot be read again in it.
	/// </summary>
	public static async ValueTask SaveAsync(
		IIdempotencyStore store,
		IDataTransaction transaction,
		bool owner,
		IdempotencyEntry entry,
		CancellationToken cancellationToken)
	{
		try
		{
			await store.SaveAsync(entry, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (owner && exception is not OperationCanceledException)
		{
			await ThrowIfTakenAsync(
				store, transaction, entry.Key, entry.RequestName, entry.Scope, exception, cancellationToken)
				.ConfigureAwait(false);
			throw;
		}
	}

	/// <summary>
	/// After <paramref name="failure"/> in the behavior's own transaction: rolls it back and reads the key again.
	/// Found, a concurrent duplicate committed first, and a <see cref="ResultException"/> with 409 Conflict is thrown;
	/// not found, or not readable, the method returns and the caller rethrows <paramref name="failure"/>.
	/// </summary>
	[SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A failed re-read must not hide the failure it was reading after; the caller rethrows it.")]
	public static async ValueTask ThrowIfTakenAsync(
		IIdempotencyStore store,
		IDataTransaction transaction,
		string key,
		string requestName,
		string? scope,
		Exception failure,
		CancellationToken cancellationToken)
	{
		await RollbackQuietlyAsync(transaction).ConfigureAwait(false);

		IdempotencyEntry? winner;
		try
		{
			winner = await store.FindAsync(key, requestName, scope, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			return;
		}

		if (winner is not null)
		{
			string message = $"A request with the idempotency key '{key}' was processed concurrently.";
			throw new ResultException(message, Result.Conflict(Header, message), failure);
		}
	}

	/// <summary>Rolls back before the key is read again, best effort: the server may already have ended the transaction
	/// (a deadlock victim, <c>XACT_ABORT</c>) while the wrapper still reports it active, and its disposal releases it.
	/// </summary>
	[SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A failed rollback must not hide the save failure or the conflict; the disposal releases it.")]
	private static async ValueTask RollbackQuietlyAsync(IDataTransaction transaction)
	{
		if (transaction.IsCompleted)
		{
			return;
		}

		try
		{
			await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception)
		{
			// The transaction is already over on the server: there is nothing left to undo.
		}
	}

	/// <summary>The name of <typeparamref name="TRequest"/>, checked once: <see langword="null"/> when the
	/// <c>RequestName</c> column cannot hold it.</summary>
	private static class Names<TRequest>
	{
		public static readonly string? Value =
			typeof(TRequest).ToString() is { Length: <= MaxRequestNameLength } name && Ascii.IsValid(name)
				? name
				: null;
	}
}
