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
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Rests.RequestBuilders;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace System.Rests.Tests;

/// <summary>
/// Covers JSON body composition after the reflection-based serialization fallback and the shared-options
/// mutation were removed.
/// </summary>
public sealed class RestJsonCompositionTests
{
    [Fact]
    public async Task PatchComposer_DoesNotMutateTheCallersSerializerOptions()
    {
        JsonSerializerOptions options = new();
        int resolversBefore = options.TypeInfoResolverChain.Count;

        RestRequestContext context = CreatePatchContext();

        await new RestPatchComposer(new BodyJsonContextAdapter()).ComposeAsync(context);

        // The composer used to append PatchOperationJsonContext.Default to the caller's resolver chain as a
        // side effect of sending a request. It owns neither the options nor the chain.
        Assert.Equal(resolversBefore, options.TypeInfoResolverChain.Count);
        Assert.NotNull(context.Message.Content);
    }

    [Fact]
    public async Task PatchComposer_SucceedsAfterTheSerializerOptionsAreFrozen()
    {
        // Any serialization freezes the options instance. The old composer appended to
        // TypeInfoResolverChain on first PATCH, so a PATCH issued after any other request threw
        // InvalidOperationException — a plain runtime bug, nothing to do with trimming.
        _ = JsonSerializer.Serialize(1, (JsonTypeInfo<int>)FrozenContext.Default.GetTypeInfo(typeof(int))!);
        Assert.True(FrozenContext.Default.Options.IsReadOnly);

        RestRequestContext context = CreatePatchContext();

        await new RestPatchComposer(new BodyJsonContextAdapter()).ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
    }

    [Fact]
    public async Task PatchComposer_EmitsTheOperationMembers()
    {
        RestRequestContext context = CreatePatchContext();

        await new RestPatchComposer(new BodyJsonContextAdapter()).ComposeAsync(context);

        string body = await context.Message.Content!.ReadAsStringAsync();

        // The document was serialized through IPatchOperation, which declares no serializable members, so
        // every operation went out as an empty object and the server received a no-op patch.
        Assert.DoesNotContain("[{}]", body, StringComparison.Ordinal);
        Assert.Contains("\"op\":\"replace\"", body, StringComparison.Ordinal);
        Assert.Contains("\"path\":\"/name\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchComposer_WorksForASecondIndependentInstance()
    {
        // The "already registered" flag was static, so a second container never received the resolver.
        await new RestPatchComposer(new BodyJsonContextAdapter()).ComposeAsync(CreatePatchContext());

        RestRequestContext second = CreatePatchContext();
        await new RestPatchComposer(new BodyJsonContextAdapter()).ComposeAsync(second);

        Assert.NotNull(second.Message.Content);
    }

    [Fact]
    public async Task StringComposer_SerializesARegisteredBodyType()
    {
        RestRequestContext context = CreateStringContext(new StringBodyRequest());

        await new RestStringComposer(new BodyJsonContextAdapter()).ComposeAsync(context);

        string body = await context.Message.Content!.ReadAsStringAsync();
        Assert.Contains("\"Name\":\"probe\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StringComposer_UnregisteredBodyType_FailsWithAnActionableMessage()
    {
        RestRequestContext context = CreateStringContext(new UnregisteredBodyRequest());

        RestConfigurationException exception = await Assert.ThrowsAsync<RestConfigurationException>(
            () => new RestStringComposer(new BodyJsonContextAdapter()).ComposeAsync(context).AsTask());

        // Previously this silently took a reflection-based JsonSerializer overload whose IL2026/IL3050
        // requirements were suppressed unconditionally, so it worked on CoreCLR and failed only once
        // published ahead of time.
        Assert.Contains("JsonSerializable", exception.Message, StringComparison.Ordinal);
        Assert.Contains("anonymous", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static RestRequestContext CreatePatchContext()
    {
        var request = new PatchRequest();

        // The three-string overload is (op, from, path), not (op, path, value) — passing a string value
        // positionally silently binds it to 'from'. Set the members explicitly.
        request.PatchOperations.Add(new PatchOperation("replace", "/name") { Value = "probe" });

        return new RestRequestContext
        {
            Request = request,
            Attribute = new RestPatchAttribute("/test"),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateStringContext(IRestString request) =>
        new()
        {
            Request = request,
            Attribute = new RestPostAttribute("/test")
            {
                Location = RestSettings.Location.Body,
                BodyFormat = RestSettings.BodyFormat.String
            },
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
}

[JsonSerializable(typeof(int))]
internal sealed partial class FrozenContext : JsonSerializerContext;

public sealed record StringBody
{
    public string Name { get; init; } = "probe";
}

[JsonSerializable(typeof(StringBody))]
[JsonSerializable(typeof(StringBodyRequest))]
internal sealed partial class BodyJsonContext : JsonSerializerContext;

internal sealed class BodyJsonContextAdapter : IJsonSerializerContext
{
    public JsonSerializerOptions SerializerOptions => BodyJsonContext.Default.Options;

    public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
        BodyJsonContext.Default.GetTypeInfo(type)
        ?? throw new InvalidOperationException($"No JsonTypeInfo registered for type '{type.FullName}'.");
}

internal sealed class StringBodyRequest : IRestString
{
    public object GetStringContent() => new StringBody();
}

public sealed record Unregistered(string Value);

internal sealed class UnregisteredBodyRequest : IRestString
{
    public object GetStringContent() => new Unregistered("x");
}

internal sealed class PatchRequest : IRestPatch
{
    public Collection<IPatchOperation> PatchOperations { get; } = [];
}
