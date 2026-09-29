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

/// <summary>How the SQL builder translates <c>==</c> and <c>!=</c> when a side can be NULL.</summary>
public enum NullSemantics
{
	/// <summary>
	/// SQL's three-valued logic, the default: <c>a &lt;&gt; b</c> is written as is and excludes the rows where either side
	/// is NULL. <c>Where(p =&gt; p.Category != "x")</c> then drops the rows whose <c>Category</c> is NULL, unlike the same
	/// LINQ query in memory.
	/// </summary>
	Relational = 0,

	/// <summary>
	/// C#'s semantics, as Entity Framework Core applies by default: comparisons between nullable columns, and between a
	/// nullable column and a value, are expanded so that NULL equals NULL and differs from any value. A nullable enum
	/// compared through <c>ToString()</c> treats NULL as <c>""</c>, the text C# gives it. The expanded predicates are longer
	/// and less SARGable, and they apply to <c>WHERE</c>, <c>HAVING</c> and <c>JOIN … ON</c> alike, so they can change join
	/// cardinality too.
	/// </summary>
	CSharp = 1,
}
