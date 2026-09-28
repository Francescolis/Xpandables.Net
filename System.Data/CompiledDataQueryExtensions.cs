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
/// Executes compiled queries against a repository: each method binds the arguments and hands the
/// bound query to the matching <see cref="IDataRepository{TData}"/> member, which reuses the SQL
/// produced when the query first met the repository's builder.
/// </summary>
/// <remarks>The members — every operation for every <see cref="CompiledDataQuery{TData, TResult}"/> arity — are
/// generated at build time by Xpandables.Generators.</remarks>
[GenerateCompiledQueryOverloads]
public static partial class CompiledDataQueryExtensions;
