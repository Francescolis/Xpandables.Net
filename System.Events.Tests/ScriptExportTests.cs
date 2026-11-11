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

using System.Events.Data.Scripts;

namespace System.Events.Tests;

/// <summary>The exporter writes the scripts as the providers give them, every table included.</summary>
public sealed class ScriptExportTests : IDisposable
{
	private readonly string _directory = Path.Combine(Path.GetTempPath(), $"event-scripts-{Guid.NewGuid():N}");

	public void Dispose() => Directory.Delete(_directory, recursive: true);

	[Fact]
	public void Export_WritesTheCreateAndDropScripts_WithTheSubscriptionTablesInSchemaEvent()
	{
		EventTableScriptExporter.ExportScripts(EventTableScriptProviders.PostgreSql, _directory, schema: "Ledger");

		string create = File.ReadAllText(Path.Combine(_directory, "CreateEventTables.sql"));
		string drop = File.ReadAllText(Path.Combine(_directory, "DropEventTables.sql"));
		Assert.Equal(EventTableScriptProviders.PostgreSql.GetCreateAllTablesScript("Ledger"), create);
		Assert.Contains("\"Ledger\".\"EventDomain\"", create, StringComparison.Ordinal);
		Assert.Contains("\"Event\".\"EventSubscriptions\"", create, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Ledger\".\"EventSubscriptions\"", create, StringComparison.Ordinal);
		Assert.Contains("\"Event\".\"EventSubscriptionDeadLetters\"", drop, StringComparison.Ordinal);
	}
}
