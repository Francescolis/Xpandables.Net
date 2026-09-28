using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Data.Tests;

/// <summary>The package depends on abstractions only, and the members that reach the reflection mapper say so.</summary>
public sealed class DataPackagingTests
{
	private const DynamicallyAccessedMemberTypes Mapped =
		DynamicallyAccessedMemberTypes.PublicConstructors
		| DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
		| DynamicallyAccessedMemberTypes.PublicProperties;

	[Fact]
	public void Package_DependsOnAbstractionsOnly()
	{
		string testsDir = typeof(DataPackagingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir").Value!;
		string project = File.ReadAllText(Path.Combine(testsDir, "..", "System.Data", "System.Data.csproj"));

		Assert.DoesNotContain("\"Microsoft.Extensions.Configuration\"", project, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Microsoft.Extensions.Logging\"", project, StringComparison.Ordinal);
		Assert.Contains("\"Microsoft.Extensions.Configuration.Abstractions\"", project, StringComparison.Ordinal);
		Assert.Contains("\"Microsoft.Extensions.Logging.Abstractions\"", project, StringComparison.Ordinal);
		Assert.Contains("\"Microsoft.Extensions.Options\"", project, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(typeof(IDataRepository<>))]
	[InlineData(typeof(DataRepository<>))]
	public void ReflectionMapperMembers_AreAnnotated(Type repository)
	{
		MethodInfo[] mapping = [.. repository.GetMethods(BindingFlags.Public | BindingFlags.Instance)
			.Where(method => method.Name is "QueryAsync" or "QueryPagedAsync" or "QuerySingleAsync" or "QueryFirstAsync"
				|| (method.Name == "QueryRawAsync" && method.GetParameters()[1].ParameterType != typeof(Func<,>).MakeGenericType(typeof(Common.DbDataReader), method.GetGenericArguments()[0])))];

		Assert.Equal(6, mapping.Length);
		Assert.All(mapping, method =>
		{
			Assert.NotNull(method.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
			Assert.NotNull(method.GetCustomAttribute<RequiresDynamicCodeAttribute>());
		});
		Assert.Equal(Mapped, repository.GetGenericArguments()[0].GetCustomAttribute<DynamicallyAccessedMembersAttribute>()?.MemberTypes);
		Assert.Null(repository.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
		Assert.Null(repository.GetCustomAttribute<RequiresDynamicCodeAttribute>());
	}
}
