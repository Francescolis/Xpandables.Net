using System.Reflection;

namespace System.Net.Tests;

/// <summary>Owner rule: no [Obsolete] member — a replaced member is removed and documented.</summary>
public sealed class NoObsoleteMemberTests
{
	[Fact]
	public void XpandablesNet_DeclaresNoObsoleteMember()
	{
		const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

		string[] obsolete = [.. typeof(global::System.ComponentModel.DataAnnotations.MultipleValidationException).Assembly.GetTypes()
			.SelectMany(type => type.GetMembers(all).Prepend<MemberInfo>(type))
			// The compiler marks the constructors of a type with required members [Obsolete] for older compilers
			// (with [CompilerFeatureRequired]): not a member the library declares obsolete.
			.Where(member => member.IsDefined(typeof(ObsoleteAttribute), inherit: false)
				&& !member.IsDefined(typeof(System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute), inherit: false))
			.Select(member => $"{member.DeclaringType?.FullName ?? member.Name}.{member.Name}")
			.Distinct()
			.Order()];

		Assert.Empty(obsolete);
	}
}
