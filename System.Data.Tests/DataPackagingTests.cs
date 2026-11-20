using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace System.Data.Tests;

/// <summary>The package depends on abstractions only, and nothing in it requires unreferenced or dynamic code.</summary>
public sealed class DataPackagingTests
{
	[Fact]
	public void Package_DependsOnAbstractionsOnly()
	{
		string testsDir = typeof(DataPackagingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir").Value!;
		string project = File.ReadAllText(Path.Combine(testsDir, "..", "System.Data", "System.Data.csproj"));

		Assert.DoesNotContain("\"Microsoft.Extensions.Configuration\"", project, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Microsoft.Extensions.Logging\"", project, StringComparison.Ordinal);

		// From .NET 11 the abstractions are part of the shared framework: the project gets them without a package
		// reference, and an explicit one is reported as redundant (NU1510).
		Assert.DoesNotContain("\"Microsoft.Extensions.Configuration.Abstractions\"", project, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Microsoft.Extensions.Logging.Abstractions\"", project, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Microsoft.Extensions.Options\"", project, StringComparison.Ordinal);
	}

	/// <summary>
	/// The package depends on Xpandables.Generators with its analyzers flowing to the consumer, and the generators
	/// package is a normal dependency, so an application gets [DataRecord] generation by installing Xpandables.Data.
	/// </summary>
	[Fact]
	public void Package_FlowsTheGenerators()
	{
		string root = Path.Combine(typeof(DataPackagingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.Single(attribute => attribute.Key == "DataTestsSourceDir").Value!, "..");
		string data = File.ReadAllText(Path.Combine(root, "System.Data", "System.Data.csproj"));
		string generators = File.ReadAllText(Path.Combine(root, "System.Generators", "System.Generators.csproj"));

		Assert.Contains(
			"""<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />""",
			data,
			StringComparison.Ordinal);
		Assert.DoesNotContain("<DevelopmentDependency>true</DevelopmentDependency>", generators, StringComparison.Ordinal);
	}

	/// <summary>
	/// Nothing in the public or protected surface requires unreferenced or dynamic code, and the only
	/// DynamicallyAccessedMembers left is PublicConstructors on an implementation type handed to the DI container.
	/// </summary>
	[Fact]
	public void NoPublicMember_CarriesTrimOrAotRequirements()
	{
		List<string> offenders = [];
		const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

		foreach (Type type in typeof(IDataQuery<,>).Assembly.GetExportedTypes())
		{
			CheckRequirements(type, type.FullName!);
			CheckGenericParameters(type.IsGenericTypeDefinition ? type.GetGenericArguments() : [], type.FullName!);

			foreach (MethodBase method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
			{
				if (!(method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly))
				{
					continue;
				}

				string name = $"{type.FullName}.{method.Name}";
				CheckRequirements(method, name);
				CheckGenericParameters(method.IsGenericMethodDefinition ? method.GetGenericArguments() : [], name);
				foreach (ParameterInfo parameter in method.GetParameters())
				{
					if (parameter.GetCustomAttribute<DynamicallyAccessedMembersAttribute>() is { } annotation)
					{
						offenders.Add($"{name}({parameter.Name}): {annotation.MemberTypes}");
					}
				}
			}
		}

		Assert.Empty(offenders);

		void CheckRequirements(MemberInfo member, string name)
		{
			if (member.IsDefined(typeof(RequiresUnreferencedCodeAttribute), inherit: false) || member.IsDefined(typeof(RequiresDynamicCodeAttribute), inherit: false))
			{
				offenders.Add($"{name}: requires unreferenced or dynamic code");
			}
		}

		void CheckGenericParameters(Type[] parameters, string owner)
		{
			foreach (Type parameter in parameters)
			{
				if (parameter.GetCustomAttribute<DynamicallyAccessedMembersAttribute>() is { } annotation
					&& annotation.MemberTypes != DynamicallyAccessedMemberTypes.PublicConstructors)
				{
					offenders.Add($"{owner}<{parameter.Name}>: {annotation.MemberTypes}");
				}
			}
		}
	}
}
