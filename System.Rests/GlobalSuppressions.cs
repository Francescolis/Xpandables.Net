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

using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage(
	"Design",
	"CA1054:URI-like parameters should not be strings",
	Justification =
		"Get/Post/Put/Delete/Patch/Head/Options/Trace/Connect take the request path, not a URI. The path is " +
		"relative and is resolved against the named client's BaseAddress when the request is built, so it is " +
		"routinely a fragment such as \"/users/{id}\" that carries an unsubstituted path template. Uri cannot " +
		"represent that: constructing one would either throw or force UriKind.Relative plumbing on every call " +
		"site for a value that is only ever concatenated. The type is a string because the value is a string.",
	Scope = "type",
	Target = "~T:System.Rests.RestRequestBuilder")]
