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
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;

using PublicApiGenerator;

namespace System.Data.Tests;

/// <summary>
/// Pins the public API of Xpandables.Data (System.Data review D1, spec Lot 1). On a mismatch the test writes
/// <c>PublicApi/Xpandables.Data.received.txt</c> next to the approved file and fails: review the
/// difference, then copy the received file over the approved one.
/// </summary>
/// <remarks>
/// PublicApiGenerator never prints <see cref="EditorBrowsableAttribute"/>, so the members hidden with
/// <c>[EditorBrowsable(EditorBrowsableState.Never)]</c> are listed after the API, one line each.
/// Assembly attributes are left out: they carry versions and build metadata, not API.
/// </remarks>
public sealed class PublicApiSnapshotTests
{
	private const string ApprovedFileName = "Xpandables.Data.approved.txt";
	private const string ReceivedFileName = "Xpandables.Data.received.txt";

	[Fact]
	public void PublicApi_MatchesTheApprovedSnapshot()
	{
		string directory = Path.Combine(TestsSourceDirectory(), "PublicApi");
		string approvedPath = Path.Combine(directory, ApprovedFileName);
		string receivedPath = Path.Combine(directory, ReceivedFileName);

		string received = Snapshot(typeof(IDataQuery<,>).Assembly);
		string approved = File.Exists(approvedPath) ? Normalize(File.ReadAllText(approvedPath)) : string.Empty;

		if (string.Equals(received, approved, StringComparison.Ordinal))
		{
			File.Delete(receivedPath);
			return;
		}

		Directory.CreateDirectory(directory);
		File.WriteAllText(receivedPath, received.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(true));
		Assert.Fail(
			$"The public API of Xpandables.Data differs from {approvedPath}. Review {receivedPath} "
			+ "(for example with `git diff --no-index`); if every difference is intended, copy it over the approved file.");
	}

	private static string Snapshot(Assembly assembly)
	{
		string api = assembly.GeneratePublicApi(new ApiGeneratorOptions
		{
			IncludeAssemblyAttributes = false,
			DenyNamespacePrefixes = [],
			// The state-machine type names are compiler-generated: they change when a method is added, not when the API does.
			ExcludeAttributes = ["System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute", "System.Runtime.CompilerServices.AsyncStateMachineAttribute"],
		});

		IEnumerable<string> hidden = assembly.GetExportedTypes()
			.SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
			.Where(member => member.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never })
			.Select(member => $"[EditorBrowsable(Never)] {member.DeclaringType!.FullName}: {member}")
			.Order(StringComparer.Ordinal);

		return Normalize(
			api
			+ "\n// Members hidden with [EditorBrowsable(EditorBrowsableState.Never)] (PublicApiGenerator omits the attribute):\n"
			+ string.Join("\n", hidden));
	}

	private static string Normalize(string text) =>
		text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd() + "\n";

	private static string TestsSourceDirectory() =>
		typeof(PublicApiSnapshotTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir")
			.Value!;
}
