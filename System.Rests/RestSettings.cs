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
using System.Net.Mime;
using System.Diagnostics.CodeAnalysis;

namespace System.Rests;

/// <summary>
/// Provides with <see cref="RestAttribute"/> behaviors.
/// </summary>
public static class RestSettings
{
	/// <summary>
	/// Represents the HTTP methods.
	/// </summary>
	public enum Method
	{
		/// <summary>
		/// Retrieves the information or entity that is identified 
		/// by the URI of the request.
		/// </summary>
		GET,

		/// <summary>
		/// Posts a new entity as an addition to a URI.
		/// </summary>
		POST,

		/// <summary>
		/// Replaces an entity that is identified by a URI.
		/// </summary>
		PUT,

		/// <summary>
		/// Requests that a specified URI be deleted.
		/// </summary>
		DELETE,

		/// <summary>
		/// Retrieves the message headers for the information or 
		/// entity that is identified by the URI of the request.
		/// </summary>
		HEAD,

		/// <summary>
		/// Requests that a set of changes described in the request 
		/// entity be applied to the resource identified by the Request- URI.
		/// </summary>
		PATCH,

		/// <summary>
		/// Represents a request for information about the communication 
		/// options available on the request/response chain identified by the Request-URI.
		/// </summary>
		OPTIONS,

		/// <summary>
		/// Performs a message loop-back test along the path to the target resource.
		/// </summary>
		TRACE,

		/// <summary>
		/// Establishes a tunnel to the server identified by the target resource.
		/// </summary>
		CONNECT
	}

	/// <summary>
	/// Represents the location of the request content in an HTTP request,
	/// can be combined.
	/// </summary>
	[Flags]
	public enum Location
	{
		/// <summary>
		/// Used in the content of the request.
		/// The body comes from the interface the request implements for its
		/// <see cref="BodyFormat"/>: <see cref="IRestString"/> (whose default
		/// <see cref="IRestString.GetStringContent"/> returns the request itself, serialized as JSON),
		/// <see cref="IRestPatch"/>, <see cref="IRestStream"/>,
		/// <see cref="IRestByteArray"/>,
		/// <see cref="IRestMultipart"/> or
		/// <see cref="IRestFormUrlEncoded"/>. A request that implements none of them
		/// is sent without a body.
		/// </summary>
		Body = 1,

		/// <summary>
		/// Parameters that are appended to the URL. You must implement 
		/// <see cref="IRestQueryString"/> to provide with content.
		/// </summary>
		Query = 2,

		/// <summary>
		/// Used together with Path Templating, where the parameter 
		/// value is actually part of the operation's URL.
		/// You must implement <see cref="IRestPathString"/> 
		/// to provide with content.
		/// </summary>
		Path = 4,

		/// <summary>
		/// Custom headers that are expected as part of the request. 
		/// You must implement <see cref="IRestHeader"/> 
		/// to provide with content.
		/// </summary>
		Header = 8,

		/// <summary>
		/// Used to pass a specific cookie value to the API.
		/// You must implement <see cref="IRestCookie"/> to provide with content.
		/// </summary>
		Cookie = 16,

		/// <summary>
		/// Used to pass basic auth information to the API.
		/// You must implement <see cref="IRestBasicAuthentication"/>
		/// </summary> 
		BasicAuth = 32
	}

	/// <summary>
	/// Represents the compression of the body content of an HTTP request (.NET 11 compressed contents), sent with the
	/// matching <c>Content-Encoding</c> header.
	/// </summary>
	/// <remarks>The server must accept the encoding: ASP.NET Core does with the request decompression middleware
	/// (<c>UseRequestDecompression</c>), which handles gzip, br and zstd.</remarks>
	public enum ContentEncoding
	{
		/// <summary>The body is sent as it is.</summary>
		None,

		/// <summary>The body is compressed with gzip (<c>Content-Encoding: gzip</c>).</summary>
		GZip,

		/// <summary>The body is compressed with Brotli (<c>Content-Encoding: br</c>).</summary>
		Brotli,

		/// <summary>The body is compressed with Zstandard (<c>Content-Encoding: zstd</c>).</summary>
		Zstandard
	}

	/// <summary>
	/// Represents the format of the body content in an HTTP request.
	/// </summary>
	[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "String names the body format (a string body); the member is public API.")]
	public enum BodyFormat
	{
		/// <summary>
		/// JSON body content, sent as UTF-8 bytes.
		/// The target class should implement <see cref="IRestString"/> (whose default
		/// <see cref="IRestString.GetStringContent"/> returns the request itself) or
		/// <see cref="IRestPatch"/>; a request that implements neither is sent without a body.
		/// </summary>
		String,

		/// <summary>
		/// Body content matching the <see cref="ByteArrayContent"/>.
		/// The target class should implement <see cref="IRestByteArray"/>.
		/// </summary>
		ByteArray,

		/// <summary>
		/// Body content matching the <see cref="MultipartFormDataContent"/>.
		/// The target class should implement <see cref="IRestMultipart"/>.
		/// </summary>
		Multipart,

		/// <summary>
		/// Body content matching the <see cref="StreamContent"/>.
		/// The target class should implement <see cref="IRestStream"/>.
		/// </summary>
		Stream,

		/// <summary>
		/// Body content matching the <see cref="FormUrlEncodedContent"/>.
		/// The target class should implement 
		/// <see cref="IRestFormUrlEncoded"/>.
		/// </summary>
		FormUrlEncoded
	}

	/// <summary>
	/// Media types that <see cref="MediaTypeNames"/> does not provide, and the accept lists.
	/// </summary>
	/// <remarks>Use <see cref="MediaTypeNames"/> for the others (<c>application/json</c>, <c>application/json-patch+json</c>,
	/// <c>text/plain</c>...).</remarks>
	public static class ContentType
	{
		/// <summary>
		/// Represents the APNG image content type.
		/// </summary>
		public const string Apng = "image/apng";

		/// <summary>
		/// Represents the JSON Lines content type, <c>application/jsonl</c>: as <see cref="RestAttribute.Accept"/> of a
		/// paged stream request, it asks a server that supports it (Xpandables.AspNetCore.AsyncPaged) for the items one
		/// per line, with the pagination in headers.
		/// </summary>
		public const string JsonLines = System.Text.Json.PagedJsonLines.MediaType;

		/// <summary>
		/// Represents the JSON accept headers.
		/// </summary>
		public static readonly string[] JsonHeader =
		[
			MediaTypeNames.Application.Json,
			"text/json",
			"text/x-json",
			MediaTypeNames.Text.JavaScript,
			"*+json"
		];

		/// <summary>
		/// Represents the XML accept headers.
		/// </summary>
		public static readonly string[] XmlHeader =
		[
			MediaTypeNames.Application.Xml,
			MediaTypeNames.Text.Xml,
			"*+xml",
			"*"
		];
	}

	/// <summary>
	/// The operations of a JSON Patch document (RFC 6902); <see cref="Patch"/> builds them and documents each one.
	/// </summary>
	public static class Operation
	{
		/// <summary>The <c>add</c> operation (RFC 6902 section 4.1); see <see cref="Patch.Add(string, object)"/>.</summary>
		public const string Add = "add";

		/// <summary>The <c>remove</c> operation (RFC 6902 section 4.2); see <see cref="Patch.Remove(string)"/>.</summary>
		public const string Remove = "remove";

		/// <summary>The <c>replace</c> operation (RFC 6902 section 4.3); see <see cref="Patch.Replace(string, object)"/>.</summary>
		public const string Replace = "replace";

		/// <summary>The <c>move</c> operation (RFC 6902 section 4.4); see <see cref="Patch.Move(string, string)"/>.</summary>
		public const string Move = "move";

		/// <summary>The <c>copy</c> operation (RFC 6902 section 4.5); see <see cref="Patch.Copy(string, string)"/>.</summary>
		public const string Copy = "copy";

		/// <summary>The <c>test</c> operation (RFC 6902 section 4.6); see <see cref="Patch.Test(string, object)"/>.</summary>
		public const string Test = "test";
	}

	/// <summary>
	/// A helper used to build patch operations.
	/// </summary>
	public static class Patch
	{
		/// <summary>
		/// The <see cref="Add"/> operation performs one of the following 
		/// functions, depending upon what the target location references:
		/// <list type="number">
		///     <item>If path points to an array element: inserts new element 
		///         before the one specified by path.</item>
		///     <item>If path points to a property: sets the property value.</item>
		///     <item>If path points to a nonexistent location:
		///         <list type="bullet">
		///             <item>If the resource to patch is a dynamic object: 
		///                 adds a property.</item>
		///             <item>If the resource to patch is a static object: 
		///             the request fails.</item>
		///         </list>
		///     </item>
		/// </list>
		/// <example>
		/// For example:
		/// <code> { "op": "add", "path": "/a/b/c", "value": [ "foo", "bar" ] }</code>
		/// </example>
		/// </summary>
		/// <param name="path">The target location.</param>
		/// <param name="value">The content specifies the value to be 
		/// added.</param>
		/// <returns>The "Add" operation with the specified path and value
		/// .</returns>
		public static IPatchOperation Add(string path, object? value)
			=> new PatchOperation(Operation.Add, path) { Value = value };

		/// <summary>
		/// The <see cref="Remove"/> operation removes the value at the target 
		/// location :
		/// <list type="number">
		///     <item>If path points to an array element: removes the element
		///     .</item>
		///     <item>If path points to a property:</item>
		///     <list type="bullet">
		///         <item>If resource to patch is a dynamic object: removes 
		///         the property.</item>
		///         <item>If resource to patch is a static object:
		///             <list type="number">
		///                 <item>If the property is nullable: sets it to null
		///                 .</item>
		///                 <item>If the property is non-nullable, sets it to 
		///                 default{T}.</item>
		///             </list>
		///         </item>
		///     </list>
		/// </list>
		/// <example>
		/// For example:
		/// <code> { "op": "remove", "path": "/a/b/c" }</code>
		/// </example>
		/// </summary>
		/// <param name="path">The target location.</param>
		/// <returns>The "Remove" operation with the specified path.</returns>
		public static IPatchOperation Remove(string path)
			=> new PatchOperation(Operation.Remove, path);

		/// <summary>
		/// The <see cref="Replace"/> operation replaces the value at the target 
		/// location with a new value. The operation object MUST contain a 
		/// "value" member whose content specifies the replacement value.
		/// <para>This operation is functionally the same as a remove followed 
		/// by an add.</para>
		/// <example>
		/// For example:
		/// <code> { "op": "replace", "path": "/a/b/c", "value": 42 }</code>
		/// </example>
		/// </summary>
		/// <remarks>The target location MUST exist for the operation to be 
		/// successful.</remarks>
		/// <param name="path">The target location.</param>
		/// <param name="value">The content of the new value.</param>
		/// <returns>The "Replace" operation with the specified path and the 
		/// value.</returns>
		public static IPatchOperation Replace(string path, object? value)
			=> new PatchOperation(Operation.Replace, path) { Value = value };

		/// <summary>
		/// The <see cref="Move"/> operation removes the value at a specified 
		/// location and adds it to the target location.
		/// <list type="number">
		///     <item>If path points to an array element: copies from element 
		///     to location of path element,
		/// then runs a remove operation on the from element.</item>
		///     <item>If path points to a property: copies value of from 
		///     property to path property,
		/// then runs a remove operation on the from property.</item>
		///     <item>If path points to a nonexistent property:
		///         <list type="bullet">
		///             <item>If the resource to patch is a static object: 
		///             the request fails.</item>
		///             <item>If the resource to patch is a dynamic object: 
		///             copies from property to location indicated by path,
		/// then runs a remove operation on the from property.</item>
		///         </list>
		///     </item>
		/// </list>
		/// <example>
		/// For example:
		/// <code> { "op": "move", "from": "/a/b/c", "path": "/a/b/d" }</code>
		/// </example>
		/// </summary>
		/// <param name="from">A string containing a JSON pointer value that 
		/// references the location in the target document to move the value 
		/// from.</param>
		/// <param name="path">The target location to receive the value from 
		/// the 'from' location.</param>
		/// <returns>The "Move" operation with the specified from and path 
		/// values.</returns>
		public static IPatchOperation Move(string from, string path)
			=> new PatchOperation(Operation.Move, path) { From = from };

		/// <summary>
		/// The <see cref="Copy"/> operation copies the value at a specified 
		/// location to the target location. The operation object MUST contain 
		/// a "from" member, which is a string containing a JSON Pointer value 
		/// that references the location in the target document to copy the 
		/// value from.
		/// <example>
		/// For example:
		/// <code> { "op": "copy", "from": "/a/b/c", "path": "/a/b/e" }</code>
		/// </example>
		/// </summary>
		/// <remarks>This operation is functionally the same as a move operation 
		/// without the final remove step.</remarks>
		/// <param name="from">A string containing a JSON pointer value that 
		/// references the location in the target document to copy the value 
		/// from.</param>
		/// <param name="path">The target location to receive the value from 
		/// the 'from' location.</param>
		/// <returns>The "Copy" operation with the specified from and path 
		/// values.</returns>
		public static IPatchOperation Copy(string from, string path)
			=> new PatchOperation(Operation.Copy, path) { From = from };

		/// <summary>
		///  The <see cref="Test"/> operation tests that a value at the target 
		///  location is equal to a specified value.
		///  <para>If the value at the location indicated by path is different 
		///  from the value provided in value, the request fails. 
		///  In that case, the whole PATCH request fails even if all other 
		///  operations in the patch document would otherwise succeed.</para>
		/// <example>
		/// For example:
		/// <code>  { "op": "test", "path": "/a/b/c", "value": "foo" }</code>
		/// </example>
		/// </summary>
		/// <remarks>The test operation is commonly used to prevent an update 
		/// when there's a concurrency conflict.</remarks>
		/// <param name="path">The target location the value must be equal to 
		/// the specified one.</param>
		/// <param name="value">The value to be compared to the target location
		/// .</param>
		/// <returns>The "test" operation with the specified path and value
		/// .</returns>
		public static IPatchOperation Test(string path, object? value)
			=> new PatchOperation(Operation.Test, path) { Value = value };
	}
}
