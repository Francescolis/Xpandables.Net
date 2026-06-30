using System.Diagnostics.CodeAnalysis;
using System.Results;

namespace System.Rests;

/// <summary>
/// Provides extension methods for <see cref="RestResponse"/> instances, including validated type conversions.
/// </summary>
public static class RestResponseExtensions
{
	/// <summary>
	/// Converts a non-generic RestResponse to a generic <see cref="RestResponse{TResult}"/> instance with type validation.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This method validates that the Result property of the input response is compatible with the target type TResult.
	/// If types are incompatible, an InvalidOperationException is thrown (or default is returned if throwOnMismatch is false).
	/// </para>
	/// </remarks>
	/// <typeparam name="TResult">The target result value type.</typeparam>
	/// <param name="response">The RestResponse to convert. Cannot be null.</param>
	/// <param name="throwOnMismatch">
	/// If true, throws InvalidOperationException when Result type is incompatible with TResult; 
	/// if false, silently returns default(TResult). Default is true for safety.
	/// </param>
	/// <returns>A generic RestResponse{TResult} with validated type conversion, or throws if validation fails and throwOnMismatch is true.</returns>
	/// <exception cref="ArgumentNullException">Thrown when response is null.</exception>
	/// <exception cref="InvalidOperationException">Thrown when the Result value type is incompatible with TResult and throwOnMismatch is true.</exception>
	[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "We are accessing private properties on Result for validation; reflection is safe here.")]
	public static RestResponse<TResult> ToRestResponseValidated<TResult>(
		this RestResponse response,
		bool throwOnMismatch = true)
	{
		ArgumentNullException.ThrowIfNull(response);

		// Use Result.TryGetValue<TResult>() for safe type-aware conversion
		if (response.Result.TryGetValue(out TResult? resultValue))
		{
			// Value exists and is compatible with TResult
			return new()
			{
				Result = Result.Success(resultValue, response.Result.StatusCode),
				Version = response.Version,
				ReasonPhrase = response.ReasonPhrase
			};
		}

		// No value or type mismatch
		if (throwOnMismatch && response.Result.GetObjectValue() is not null)
		{
			Type? valueType = response.Result.GetObjectValue()?.GetType();
			Type targetType = typeof(TResult);
			throw new InvalidOperationException(
				$"Cannot convert Result value of type '{valueType?.Name ?? "null"}' to target type '{targetType.Name}'. " +
				"Use explicit cast or call with throwOnMismatch=false to get default(TResult).");
		}

		// Safe fallback conversion
		return new()
		{
			Result = response.Result.ToResult<TResult>(),
			Version = response.Version,
			ReasonPhrase = response.ReasonPhrase
		};
	}
}
