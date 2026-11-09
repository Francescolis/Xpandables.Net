using System.ComponentModel.DataAnnotations;

namespace System.Validations.Tests;

/// <summary>
/// A generator warning is suppressed by #pragma at its location: this project treats XVA001 as an error, so the build
/// fails if the pragma below does not apply (generator locations used to be re-created outside the syntax tree).
/// </summary>
public sealed class PragmaSuppressionTests
{
	[Fact]
	public void PrivateValidator_UnderAPragma_BuildsWithoutXVA001() =>
		Assert.Empty(new Hidden().Validate(new Entity()));

#pragma warning disable XVA004 // its validator is private, hence not registered by the generated method, and used by hand below
	public sealed record Entity : IRequiresValidation;
#pragma warning restore XVA004

#pragma warning disable XVA001 // registered by hand on purpose: the generated registration cannot name a private validator
	private sealed class Hidden : Validator<Entity>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Entity instance) => [];
	}
#pragma warning restore XVA001
}
