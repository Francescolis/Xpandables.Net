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
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Data;

/// <summary>
/// The registry of data record metadata. The generated module initializer of each assembly that declares data records
/// registers them; the library looks them up here instead of reflecting over the types.
/// </summary>
public static class DataRecords
{
	private static readonly ConcurrentDictionary<Type, DataRecordMetadata> _records = new();

	/// <summary>Registers the metadata of <typeparamref name="T"/>. A type registered twice keeps its first metadata.</summary>
	/// <typeparam name="T">The record type.</typeparam>
	/// <param name="metadata">The metadata.</param>
	public static void Register<T>(DataRecordMetadata<T> metadata)
	{
		ArgumentNullException.ThrowIfNull(metadata);
		if (_records.TryAdd(typeof(T), metadata))
		{
			Cache<T>.Value = metadata;
		}
	}

	/// <summary>Returns the metadata of <typeparamref name="T"/>.</summary>
	/// <typeparam name="T">The record type.</typeparam>
	/// <returns>The metadata.</returns>
	/// <exception cref="InvalidOperationException"><typeparamref name="T"/> is not a data record.</exception>
	public static DataRecordMetadata<T> Get<T>() =>
		Cache<T>.Value ?? (DataRecordMetadata<T>)Get(typeof(T));

	/// <summary>Returns the metadata of <paramref name="recordType"/>.</summary>
	/// <param name="recordType">The record type.</param>
	/// <returns>The metadata.</returns>
	/// <exception cref="InvalidOperationException"><paramref name="recordType"/> is not a data record.</exception>
	public static DataRecordMetadata Get(Type recordType) =>
		TryGet(recordType, out DataRecordMetadata? metadata)
			? metadata
			: throw new InvalidOperationException(
				$"'{recordType.Name}' is not a data record: mark it [DataRecord] or add [assembly: DataRecord(typeof({recordType.Name}))].");

	/// <summary>Returns the metadata of <paramref name="recordType"/>, if it is a data record.</summary>
	/// <param name="recordType">The record type.</param>
	/// <param name="metadata">The metadata, when found.</param>
	/// <returns>Whether <paramref name="recordType"/> is a data record.</returns>
	public static bool TryGet(Type recordType, [NotNullWhen(true)] out DataRecordMetadata? metadata)
	{
		ArgumentNullException.ThrowIfNull(recordType);
		if (_records.TryGetValue(recordType, out metadata))
		{
			return true;
		}

		// A module initializer runs before the first method of its module runs, not when one of its types is merely
		// named (a query over an entity may not have called any code of the entity's assembly yet): run it, then look again.
		RuntimeHelpers.RunModuleConstructor(recordType.Module.ModuleHandle);
		return _records.TryGetValue(recordType, out metadata);
	}

	/// <summary>The generic fast path, filled on registration.</summary>
	[SuppressMessage("Design", "CA1812:Avoid uninstantiated internal classes", Justification = "Static holder.")]
	private static class Cache<T>
	{
		[SuppressMessage("Usage", "CA2211:Non-constant fields should not be visible", Justification = "Private nested holder.")]
		public static DataRecordMetadata<T>? Value;
	}
}
