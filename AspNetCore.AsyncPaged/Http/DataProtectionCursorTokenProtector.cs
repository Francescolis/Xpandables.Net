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
using System.Security.Cryptography;

using Microsoft.AspNetCore.DataProtection;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Protects continuation tokens with ASP.NET Core Data Protection: authenticated and encrypted with the application's key
/// ring, so a client can neither read nor forge a position.
/// </summary>
internal sealed class DataProtectionCursorTokenProtector(IDataProtectionProvider provider) : ICursorTokenProtector
{
	internal const string Purpose = "Xpandables.AsyncPaged.ContinuationToken";

	private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

	public byte[] Protect(ReadOnlySpan<byte> token) => _protector.Protect(token.ToArray());

	public byte[]? Unprotect(ReadOnlySpan<byte> protectedToken)
	{
		try
		{
			return _protector.Unprotect(protectedToken.ToArray());
		}
		catch (CryptographicException)
		{
			// Altered, another key ring, or never protected: not a token this application issued.
			return null;
		}
	}
}
