using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace System.Data.Tests;

/// <summary>
/// Pins the SQL every dialect produces for every construct the translator supports (System.Data review D3b): the builder
/// architecture changes, the SQL does not. On a mismatch the test writes <c>Golden/{dialect}.received.sql</c> next to the
/// approved file and fails: review the difference, then copy the received file over the approved one.
/// </summary>
public sealed class SqlGoldenTests
{
	public static TheoryData<string> Dialects => ["Ms", "Postgre", "My", "Oracle", "Lite"];

	internal static IDataSqlBuilder Create(string dialect, DataSqlBuilderOptions? options) => dialect switch
	{
		"Ms" => new MsDataSqlBuilder(options),
		"Postgre" => new PostgreDataSqlBuilder(options),
		"My" => new MyDataSqlBuilder(options),
		"Oracle" => new OracleDataSqlBuilder(options),
		_ => new LiteDataSqlBuilder(options),
	};

	[Theory]
	[MemberData(nameof(Dialects))]
	public void Sql_MatchesTheApprovedCorpus(string dialect) =>
		AssertMatchesApproved(dialect, Render(options => Create(dialect, options)));

	[Theory]
	[MemberData(nameof(Dialects))]
	public void EveryPlaceholder_NamesOneParameter_AndEveryParameterIsNamed(string dialect)
	{
		string prefix = dialect == "Oracle" ? ":" : "@";
		foreach (GoldenCase golden in GoldenCases.All)
		{
			SqlQueryResult result;
			try
			{
				result = golden.Build(Create(dialect, golden.Options));
			}
			catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
			{
				continue;
			}

			Assert.True(
				result.Parameters.Select(parameter => parameter.Name).Distinct().Count() == result.Parameters.Count,
				$"{golden.Name}: duplicate parameter names");
			foreach (Match placeholder in Regex.Matches(result.Sql, Regex.Escape(prefix) + @"p\d+\b"))
			{
				Assert.True(
					result.Parameters.Any(parameter => prefix + parameter.Name == placeholder.Value),
					$"{golden.Name}: {placeholder.Value} has no parameter");
			}

			// The reverse: a parameter no placeholder names is rejected by some providers (ODP.NET binding by name).
			foreach (SqlParameter parameter in result.Parameters)
			{
				Assert.True(
					Regex.IsMatch(result.Sql, Regex.Escape(prefix + parameter.Name) + @"\b"),
					$"{golden.Name}: {prefix}{parameter.Name} is not in the SQL");
			}
		}
	}

	[Fact]
	public void Oracle_EveryPlaceholder_AppearsOnce()
	{
		// ODP.NET binds by position: a placeholder written twice would take two values.
		foreach (GoldenCase golden in GoldenCases.All)
		{
			SqlQueryResult result;
			try
			{
				result = golden.Build(Create("Oracle", golden.Options));
			}
			catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
			{
				continue;
			}

			foreach (IGrouping<string, Match> placeholder in Regex.Matches(result.Sql, @":p\d+\b").GroupBy(match => match.Value))
			{
				Assert.True(placeholder.Count() == 1, $"{golden.Name}: {placeholder.Key} appears {placeholder.Count()} times");
			}
		}
	}

	internal static void AssertMatchesApproved(string dialect, string received)
	{
		string directory = Path.Combine(TestsSourceDirectory(), "Golden");
		string approvedPath = Path.Combine(directory, $"{dialect}.approved.sql");
		string receivedPath = Path.Combine(directory, $"{dialect}.received.sql");
		string approved = File.Exists(approvedPath) ? File.ReadAllText(approvedPath).Replace("\r\n", "\n", StringComparison.Ordinal) : string.Empty;
		if (string.Equals(received, approved, StringComparison.Ordinal))
		{
			File.Delete(receivedPath);
			return;
		}

		File.WriteAllText(receivedPath, received.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(true));
		Assert.Fail($"The {dialect} SQL differs from {approvedPath}. Review {receivedPath} and copy it over the approved file when the difference is intended.");
	}

	internal static string Render(Func<DataSqlBuilderOptions?, IDataSqlBuilder> create)
	{
		var text = new StringBuilder();
		foreach (GoldenCase golden in GoldenCases.All)
		{
			text.Append("=== ").Append(golden.Name).Append('\n');
			try
			{
				SqlQueryResult result = golden.Build(create(golden.Options));
				text.Append(result.Sql.Replace("\r\n", "\n", StringComparison.Ordinal)).Append('\n');
				foreach (SqlParameter parameter in result.Parameters)
				{
					text.Append(Describe(parameter)).Append('\n');
				}
			}
			catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
			{
				text.Append("!! ").Append(exception.GetType().Name).Append(": ").Append(exception.Message).Append('\n');
			}
		}

		return text.ToString();
	}

	private static string Describe(SqlParameter parameter)
	{
		var line = new StringBuilder("  ").Append(parameter.Name).Append(" = ").Append(Format(parameter.Value));
		if (parameter.Type is not null)
		{
			line.Append(" (").Append(parameter.Type.Name).Append(')');
		}

		if (parameter.ArgumentIndex >= 0)
		{
			line.Append(" [slot ").Append(parameter.ArgumentIndex).Append(parameter.ArgumentTransform is null ? "]" : ", transformed]");
		}

		if (parameter.Kind != SqlParameterKind.Scalar)
		{
			line.Append(" [").Append(parameter.Kind).Append(' ').Append(parameter.TypeName ?? parameter.ElementType?.Name).Append(" x").Append(parameter.Values?.Count ?? 0).Append(']');
		}

		if (parameter.Direction != ParameterDirection.Input)
		{
			line.Append(" [").Append(parameter.Direction).Append(']');
		}

		return line.ToString();
	}

	private static string Format(object? value) => value switch
	{
		null => "NULL",
		string text => $"'{text}'",
		DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
		Enum member => $"{member.GetType().Name}.{member}",
		IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
		_ => value.ToString() ?? string.Empty,
	};

	internal static string TestsSourceDirectory() =>
		typeof(SqlGoldenTests).Assembly
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir")
			.Value!;
}
