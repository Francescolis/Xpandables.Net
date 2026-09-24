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
using System.Runtime.Serialization;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.ComponentModel.DataAnnotations;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Represents an exception that is thrown when multiple validation errors occur.
/// </summary>
[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "The exception carries the validation results it reports; a constructor without them would create an instance that breaks the ValidationResults contract.")]
public sealed class MultipleValidationException : ValidationException
{
	/// <summary>
	/// Contains the collection of validation errors that caused this exception. Each error is represented as a <see cref="ValidationResult"/> object.
	/// </summary>
	public IReadOnlyCollection<ValidationResult> ValidationResults { get; }

	/// <summary>
	/// Constructs a new instance of the <see cref="MultipleValidationException"/> class with the specified collection of validation errors.
	/// </summary>
	/// <param name="errors">The collection of validation errors that caused this exception.</param>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="errors"/> parameter is null.</exception>
	public MultipleValidationException(IEnumerable<ValidationResult> errors)
		: base(BuildErrorMessage(errors))
	{
		ValidationResults = (errors ?? throw new ArgumentNullException(nameof(errors))).ToList();
	}

	/// <summary>
	/// Constructs a new instance of the <see cref="MultipleValidationException"/> class with the specified error message and collection of validation errors.
	/// </summary>
	/// <param name="message">The error message that explains the reason for the exception.</param>
	/// <param name="errors">The collection of validation errors that caused this exception.</param>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="errors"/> parameter is null.</exception>
	public MultipleValidationException(string message, IEnumerable<ValidationResult> errors)
		: base($"{message}{Environment.NewLine}{BuildErrorMessage(errors)}")
	{
		ValidationResults = (errors ?? throw new ArgumentNullException(nameof(errors))).ToList();
	}

	/// <summary>
	/// Constructs a new instance of the <see cref="MultipleValidationException"/> class with the specified error message,
	/// collection of validation errors, and a reference to the inner exception that is the cause of this exception.
	/// </summary>
	/// <param name="message">The error message that explains the reason for the exception.</param>
	/// <param name="errors">The collection of validation errors that caused this exception.</param>
	/// <param name="innerException">The exception that is the cause of the current exception.</param>
	/// <exception cref="ArgumentNullException">Thrown when the <paramref name="errors"/> parameter is null.</exception>
	public MultipleValidationException(string message, IEnumerable<ValidationResult> errors, Exception innerException)
		: base($"{message}{Environment.NewLine}{BuildErrorMessage(errors)}", innerException)
	{
		ValidationResults = (errors ?? throw new ArgumentNullException(nameof(errors))).ToList();
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MultipleValidationException"/> class with serialized data.
	/// </summary>
	/// <param name="info">The <see cref="SerializationInfo"/> that holds the serialized object data.</param>
	/// <param name="context">The <see cref="StreamingContext"/> that contains contextual information about the source or destination.</param>
	[Obsolete("This constructor is obsolete and will be removed in future versions. Use the constructor that accepts a collection of validation errors instead.")]
	public MultipleValidationException(SerializationInfo info, StreamingContext context) : base(info, context)
	{
		ValidationResults = (info.GetValue("errors", typeof(IEnumerable<ValidationResult>)) as IEnumerable<ValidationResult> ?? []).ToList();
	}

	/// <inheritdoc/>
	[Obsolete("This method is obsolete and will be removed in future versions. Use the constructor that accepts a collection of validation errors instead.")]
	public override void GetObjectData(SerializationInfo info, StreamingContext context)
	{
		ArgumentNullException.ThrowIfNull(info);

		info.AddValue("errors", ValidationResults);
		base.GetObjectData(info, context);
	}

	private static string BuildErrorMessage(IEnumerable<ValidationResult> errors)
	{
		ArgumentNullException.ThrowIfNull(errors);

		IEnumerable<string> message = errors.SelectMany(e =>
		{
			IEnumerable<string> memberNames = e.MemberNames ?? [];
			return memberNames.Any()
				? memberNames.Select(m => $"{m}: {e.ErrorMessage}")
				: [$"{e.ErrorMessage}"];
		});
		return $"Multiple validation errors occurred: {string.Join(", ", message)}";
	}
}
