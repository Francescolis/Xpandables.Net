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
namespace System.Data;

/// <summary>
/// The parts of a single-row INSERT whose generated key the statement returns, for
/// <see cref="SqlDialectDefinition.WriteInsertWithIdentity"/>. Every part is already SQL text: the quoted table, the
/// parenthesized column list, the parenthesized value list (its parameters are declared) and the quoted identity column.
/// </summary>
/// <param name="Table">The quoted table name.</param>
/// <param name="Columns">The parenthesized column list.</param>
/// <param name="Values">The parenthesized value list.</param>
/// <param name="IdentityColumn">The quoted identity column.</param>
/// <param name="IdentityType">The CLR type of the identity, for an output parameter.</param>
public readonly record struct SqlIdentityInsert(string Table, string Columns, string Values, string IdentityColumn, Type IdentityType);
