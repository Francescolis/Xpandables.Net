namespace AspNetCore.Mvc.Tests;

using System.Net;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;

/// <summary>
/// MVC's model state becomes a result whose errors are added directly, in the model state's order.
/// </summary>
public sealed class ModelStatePassTests
{
	[Fact]
	public void Errors_AreAddedInOrder_TheModelLevelKeysMerged()
	{
		var modelState = new ModelStateDictionary();
		modelState.AddModelError("Name", "required");
		modelState.AddModelError("Name", "too short");
		modelState.AddModelError("", "model");
		modelState.AddModelError("$", "root");
		modelState.AddModelError("Email", "");
		modelState.SetModelValue("Valid", "x", "x");

		Result result = modelState.ToResult(HttpStatusCode.UnprocessableEntity, isDevelopment: true);

		Assert.Equal(HttpStatusCode.UnprocessableEntity, result.StatusCode);
		// The model state's order: the model level (its root) first.
		Assert.Equal(["$", "Name", "Email"], result.Errors.Select(static entry => entry.Key));
		Assert.Equal("required,too short", result.Errors["Name"]!.Values.ToString());
		Assert.Equal("model,root", result.Errors["$"]!.Values.ToString());
		Assert.Equal("The input was not valid.", result.Errors["Email"]!.Values.ToString());
	}

	[Fact]
	public void TwoErrors_CostTheResultAndItsErrors()
	{
		var modelState = new ModelStateDictionary();
		modelState.AddModelError("Name", "The Name field is required.");
		modelState.AddModelError("Email", "The Email field is not a valid e-mail address.");
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			Result result = modelState.ToResult();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.Equal(2, result.Errors.Count);
		}

		Assert.InRange(least, 1, 700);
	}

	[Fact]
	public void ValidModelState_HasNoErrors()
	{
		Result result = new ModelStateDictionary().ToResult();

		Assert.False(result.HasErrors);
		Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
	}
}
