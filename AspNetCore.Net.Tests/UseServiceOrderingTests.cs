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
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Net.Tests;

/// <summary>
/// The generated <c>UseXServicesGenerated</c> (Xpandables.Generators) honours the ordering contract that
/// <see cref="IUseService.Order"/> declares (A1: it replaces the reflection scan <c>UseXServices(assemblies)</c>).
/// </summary>
public sealed class UseServiceOrderingTests
{
    [Fact]
    public void UseXServicesGenerated_InvokesInOrder()
    {
        OrderRecorder.Reset();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<OrderRecorder>();

        using WebApplication app = builder.Build();

        app.UseXServicesGenerated();

        // Declared order is 30, 10, 20 across the three types below.
        Assert.Equal(["first", "second", "third"], OrderRecorder.Invocations);
    }

    [Fact]
    public async Task UseXServicesGeneratedAsync_InvokesInOrder()
    {
        OrderRecorder.Reset();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<OrderRecorder>();

        await using WebApplication app = builder.Build();

        await app.UseXServicesGeneratedAsync();

        Assert.Equal(["first", "second", "third"], OrderRecorder.Invocations);
    }
}

public sealed class OrderRecorder
{
    private static readonly List<string> s_invocations = [];

    public static IReadOnlyList<string> Invocations
    {
        get { lock (s_invocations) { return [.. s_invocations]; } }
    }

    public static void Reset()
    {
        lock (s_invocations) { s_invocations.Clear(); }
    }

    public void Record(string name)
    {
        lock (s_invocations) { s_invocations.Add(name); }
    }
}

// These types are discovered by any assembly scan in this test project, so they record only when an
// OrderRecorder is present and are otherwise inert.
public sealed class ThirdUseService : IUseService
{
    public int Order => 30;

    public void UseServices(WebApplication application) =>
        application.Services.GetService<OrderRecorder>()?.Record("third");

    public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default)
    {
        UseServices(application);
        return Task.CompletedTask;
    }
}

public sealed class FirstUseService : IUseService
{
    public int Order => 10;

    public void UseServices(WebApplication application) =>
        application.Services.GetService<OrderRecorder>()?.Record("first");

    public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default)
    {
        UseServices(application);
        return Task.CompletedTask;
    }
}

/// <summary>Resolves what it needs from <c>application.Services</c>: the generated code builds it with <c>new</c>.</summary>
public sealed class SecondUseService : IUseService
{
    public int Order => 20;

    public void UseServices(WebApplication application) =>
        application.Services.GetService<OrderRecorder>()?.Record("second");

    public Task UseServicesAsync(WebApplication application, CancellationToken cancellationToken = default)
    {
        UseServices(application);
        return Task.CompletedTask;
    }
}
