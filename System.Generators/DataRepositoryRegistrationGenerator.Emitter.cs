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
using System.Generators;
using System.Text;

namespace System.Data;

public sealed partial class DataRepositoryRegistrationGenerator
{
	/// <summary>Writes the registration method.</summary>
	private static class Emitter
	{
		private const string Di = "global::Microsoft.Extensions.DependencyInjection.";

		public static string Emit(IReadOnlyList<RepositoryModel> repositories)
		{
			var sb = new StringBuilder();
			sb.Append(GeneratedText.Header(repositories.SelectMany(static repository => repository.SuppressedIds.Items)));
			sb.Append('\n');
			sb.Append("namespace Microsoft.Extensions.DependencyInjection;\n\n");
			sb.Append("/// <summary>Registers the data repositories declared in this assembly.</summary>\n");
			sb.Append("internal static class GeneratedDataRepositoryRegistrationExtensions\n{\n");
			sb.Append("\t/// <summary>\n");
			sb.Append("\t/// Registers each data repository declared in this assembly, served under each of its repository interfaces\n");
			sb.Append("\t/// by one instance, unless the repository or the interface is already registered.\n");
			sb.Append("\t/// </summary>\n");
			sb.Append("\t/// <param name=\"services\">The service collection.</param>\n");
			sb.Append("\t/// <param name=\"lifetime\">The lifetime of the repositories.</param>\n");
			sb.Append("\t/// <returns>The service collection.</returns>\n");
			sb.Append("\tpublic static ").Append(Di).Append("IServiceCollection AddXDataRepositoriesGenerated(this ").Append(Di)
				.Append("IServiceCollection services, ").Append(Di).Append("ServiceLifetime lifetime = ").Append(Di).Append("ServiceLifetime.Scoped)\n");
			sb.Append("\t{\n");
			sb.Append("\t\tglobal::System.ArgumentNullException.ThrowIfNull(services);\n");
			foreach (RepositoryModel repository in repositories)
			{
				// The repository once, and each interface forwarding to it: a class serving two interfaces is not built twice.
				sb.Append("\t\t").Append(Di).Append("Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, new ").Append(Di)
					.Append("ServiceDescriptor(typeof(").Append(repository.Implementation).Append("), typeof(").Append(repository.Implementation).Append("), lifetime));\n");
				foreach (string contract in repository.Interfaces)
				{
					sb.Append("\t\t").Append(Di).Append("Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services, new ").Append(Di)
						.Append("ServiceDescriptor(typeof(").Append(contract).Append("), static provider => ").Append(Di)
						.Append("ServiceProviderServiceExtensions.GetRequiredService<").Append(repository.Implementation).Append(">(provider), lifetime));\n");
				}
			}

			sb.Append("\t\treturn services;\n\t}\n}\n");
			return sb.ToString();
		}
	}
}
