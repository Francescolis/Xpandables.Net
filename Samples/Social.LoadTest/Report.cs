using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Social.LoadTest;

internal static partial class Report
{
	public static string Markdown(IReadOnlyList<StepResult> steps, string environment)
	{
		var text = new StringBuilder();
		_ = text.AppendLine(CultureInfo.InvariantCulture, $"# Social load test — {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC");
		_ = text.AppendLine().AppendLine(environment).AppendLine();
		_ = text.AppendLine("| Users | Duration | Requests | Requests/s | Retried 409 | Unexpected | Violations | Outbox drained | Notification age at check p50 | p95 |");
		_ = text.AppendLine("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
		foreach (StepResult step in steps)
		{
			_ = text.AppendLine(CultureInfo.InvariantCulture,
				$"| {step.Users} | {step.Elapsed.TotalSeconds:F1} s | {step.Requests} | {step.Requests / step.Elapsed.TotalSeconds:F0} | {step.Retries} | {step.Unexpected} | {step.Violations.Count} | {step.Drained.TotalSeconds:F1} s | {step.DeliveryP50:F0} ms | {step.DeliveryP95:F0} ms |");
		}

		foreach (StepResult step in steps)
		{
			_ = text.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {step.Users} users").AppendLine();
			_ = text.AppendLine("| Endpoint | Count | p50 ms | p95 ms | p99 ms | Statuses |").AppendLine("|---|---:|---:|---:|---:|---|");
			foreach (EndpointStats endpoint in step.Endpoints)
			{
				string statuses = string.Join(" ", endpoint.Statuses.OrderBy(s => s.Key).Select(s => $"{s.Key}×{s.Value}"));
				_ = text.AppendLine(CultureInfo.InvariantCulture,
					$"| {endpoint.Endpoint} | {endpoint.Count} | {endpoint.P50:F1} | {endpoint.P95:F1} | {endpoint.P99:F1} | {statuses} |");
			}

			(string Kind, int Count)[] problems = [.. Summarize([.. step.Failures, .. step.Violations])];
			if (problems.Length > 0)
			{
				_ = text.AppendLine().AppendLine("| Problem | Count |").AppendLine("|---|---:|");
				foreach ((string kind, int count) in problems)
				{
					_ = text.AppendLine(CultureInfo.InvariantCulture, $"| {kind} | {count} |");
				}
			}
		}

		return text.ToString();
	}

	/// <summary>The problems grouped by kind (their numbers replaced by <c>#</c>), most frequent first.</summary>
	public static IEnumerable<(string Kind, int Count)> Summarize(IEnumerable<string> problems) =>
		problems
			.GroupBy(problem => Numbers().Replace(problem, "#"))
			.Select(group => (group.Key, group.Count()))
			.OrderByDescending(group => group.Item2)
			.ThenBy(group => group.Key, StringComparer.Ordinal);

	[GeneratedRegex(@"\d+")]
	private static partial Regex Numbers();
}
