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
	/// <para>The converted response owns what the original owned; dispose the converted one.</para>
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
	public static RestResponse<TResult> ToRestResponseValidated<TResult>(
		this RestResponse response,
		bool throwOnMismatch = true)
	{
		ArgumentNullException.ThrowIfNull(response);

		if (throwOnMismatch
			&& !response.Result.TryGetValue(out TResult? _)
			&& response.Result.GetObjectValue() is { } value)
		{
			throw new InvalidOperationException(
				$"Cannot convert Result value of type '{value.GetType().Name}' to target type '{typeof(TResult).Name}'. " +
				"Use explicit cast or call with throwOnMismatch=false to get default(TResult).");
		}

		// The conversion takes the response over (its HTTP response, its timeout source) and keeps headers, location and
		// extensions: it used to rebuild a bare result, so disposing the original closed a converted binary or
		// streaming response, and disposing only the converted one leaked the connection.
		return response.ToRestResponse<TResult>();
	}
}
