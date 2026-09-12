namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Handlers;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class HandlerSourceGeneratorTests
{
    [Fact]
    public void GeneratesRegistrationForHandlerType()
    {
        var source = """
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }
            """;

        var output = GetGeneratedOutput(source);

        Assert.Contains("AddXRequestHandler<", output);
        Assert.Contains("global::TestNamespace.MyRequest", output);
        Assert.Contains("global::TestNamespace.MyHandler", output);
    }

    [Fact]
    public void GeneratesRegistrationForBehaviorType()
    {
        var source = """
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }

            public sealed class MyBehavior : IPipelineBehavior<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, RequestHandler<string> next, CancellationToken ct)
                    => next();
            }
            """;

        var output = GetGeneratedOutput(source);

        Assert.Contains("AddXPipelineBehavior", output);
        Assert.Contains("global::TestNamespace.MyBehavior", output);
    }

    [Fact]
    public void GeneratesRegistrationForPreBehavior()
    {
        var source = """
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }

            public sealed class MyPreBehavior : IPipelinePreBehavior<MyRequest>
            {
                public ValueTask HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => ValueTask.CompletedTask;
            }
            """;

        var output = GetGeneratedOutput(source);

        Assert.Contains("AddXPipelinePreBehavior", output);
        Assert.Contains("global::TestNamespace.MyPreBehavior", output);
    }

    [Fact]
    public void GeneratesRegistrationForPostBehavior()
    {
        var source = """
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }

            public sealed class MyPostBehavior : IPipelinePostBehavior<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, string response, CancellationToken cancellationToken = default)
                    => new ValueTask<string>(response);
            }
            """;

        var output = GetGeneratedOutput(source);

        Assert.Contains("AddXPipelinePostBehavior", output);
        Assert.Contains("global::TestNamespace.MyPostBehavior", output);
    }

    [Fact]
    public void GeneratesRegistrationForExceptionHandler()
    {
        var source = """
            using System;
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }

            public sealed class MyExceptionHandler : IRequestHandlerException<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, Exception exception, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("recovered");
            }
            """;

        var output = GetGeneratedOutput(source);

        Assert.Contains("AddXRequestHandlerException", output);
        Assert.Contains("global::TestNamespace.MyExceptionHandler", output);
    }

    [Fact]
    public void DetectsBuiltInExceptionBehavior()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace System.Handlers
            {
                public interface IRequest<out TResponse> { }
                public interface IRequestHandler<in TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
                }
                public delegate ValueTask<TResponse> RequestHandler<TResponse>();
                public interface IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken);
                }
            }

            namespace System.Handlers
            {
                public sealed class MyHandler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
                        => default;
                }

                public sealed class ExceptionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken ct)
                        => next();
                }
            }
            """;

        var output = GetGeneratedOutputForBuiltIn(source);

        Assert.Contains("AddXExceptionBehavior()", output);
        Assert.DoesNotContain("AddXPipelineBehavior<", output);
    }

    [Fact]
    public void DetectsBuiltInCachingBehavior()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace System.Handlers
            {
                public interface IRequest<out TResponse> { }
                public interface IRequestHandler<in TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
                }
                public delegate ValueTask<TResponse> RequestHandler<TResponse>();
                public interface IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken);
                }
                public interface ICacheableRequest
                {
                    string CacheKey { get; }
                }
            }

            namespace System.Handlers
            {
                public sealed class MyHandler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
                        => default;
                }

                public sealed class CachingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>, ICacheableRequest
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken ct)
                        => next();
                }
            }
            """;

        var output = GetGeneratedOutputForBuiltIn(source);

        Assert.Contains("AddXCachingBehavior()", output);
        Assert.DoesNotContain("AddXPipelineBehavior<", output);
    }

    [Fact]
    public void DetectsBuiltInAuthorizationBehavior()
    {
        var source = """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;

            namespace System.Handlers
            {
                public interface IRequest<out TResponse> { }
                public interface IRequestHandler<in TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
                }
                public delegate ValueTask<TResponse> RequestHandler<TResponse>();
                public interface IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> nextHandler, CancellationToken cancellationToken);
                }
                public interface IAuthorizedRequest
                {
                    IReadOnlyCollection<string> RequiredRoles { get; }
                }
            }

            namespace System.Handlers
            {
                public sealed class MyHandler<TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
                        => default;
                }

                public sealed class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                    where TRequest : class, IRequest<TResponse>, IAuthorizedRequest
                {
                    public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken ct)
                        => next();
                }
            }
            """;

        var output = GetGeneratedOutputForBuiltIn(source);

        Assert.Contains("AddXAuthorizationBehavior()", output);
        Assert.DoesNotContain("AddXPipelineBehavior<", output);
    }

    [Fact]
    public void ReportsDiagnosticWhenNoHandlersFound()
    {
        var source = "public class MyClass { }";

        (Compilation? compilation, GeneratorDriver? driver) = RunGenerator(source);
        driver = driver.RunGenerators(compilation);
		GeneratorDriverRunResult result = driver.GetRunResult();

        var diagnostics = result.Results
            .SelectMany(r => r.Diagnostics)
            .ToList();

		Diagnostic? hnr001 = diagnostics.FirstOrDefault(d => d.Id == "HNR001");
        Assert.NotNull(hnr001);
        Assert.Equal(
            "The HandlerSourceGenerator did not find any types implementing handler-related interfaces.",
            hnr001.GetMessage());
    }

    [Fact]
    public void GeneratesValidCSharpCode()
    {
        var source = """
            using System.Handlers;
            using System.Threading;
            using System.Threading.Tasks;

            namespace TestNamespace;

            public class MyRequest : IRequest<string> { }

            public sealed class MyHandler : IRequestHandler<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, CancellationToken cancellationToken = default)
                    => new ValueTask<string>("result");
            }

            public sealed class MyBehavior : IPipelineBehavior<MyRequest, string>
            {
                public ValueTask<string> HandleAsync(MyRequest request, RequestHandler<string> next, CancellationToken ct)
                    => next();
            }
            """;

        (Compilation? compilation, GeneratorDriver? driver) = RunGenerator(source);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation? outputCompilation, out _);

        var errors = outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.Empty(errors);
    }

    private static (Compilation Compilation, GeneratorDriver Driver) RunGenerator(string sourceCode)
    {
		SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(sourceCode);
        var compilation = CSharpCompilation.Create(
            "test",
            [syntaxTree],
            GetReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var generator = new HandlerSourceGenerator();
        var driver = CSharpGeneratorDriver.Create(generator);
        return (compilation, driver);
    }

    private static (Compilation Compilation, GeneratorDriver Driver) RunGeneratorForBuiltIn(string sourceCode)
    {
		SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(sourceCode);
        var compilation = CSharpCompilation.Create(
            "test",
            [syntaxTree],
            GetReferences(excludeHandlersAssembly: true),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var generator = new HandlerSourceGenerator();
        var driver = CSharpGeneratorDriver.Create(generator);
        return (compilation, driver);
    }

    private static string? GetAsyncPagedPath()
    {
        string? handlersDir = Path.GetDirectoryName(typeof(IRequestHandler<,>).Assembly.Location);
        if (handlersDir is null) return null;

        string path = Path.Combine(handlersDir, "Xpandables.AsyncPaged.dll");
        return File.Exists(path) ? path : null;
    }

    private static MetadataReference[] GetReferences(bool excludeHandlersAssembly = false)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = new List<MetadataReference>();

        void Add(string? p)
        {
            if (!string.IsNullOrEmpty(p) && paths.Add(p))
                refs.Add(MetadataReference.CreateFromFile(p));
        }

        Add(typeof(object).Assembly.Location);
        Add(typeof(IServiceCollection).Assembly.Location);

        if (!excludeHandlersAssembly)
        {
            Add(typeof(IRequestHandler<,>).Assembly.Location);
            Add(GetAsyncPagedPath());
        }

        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic)
                continue;

            if (excludeHandlersAssembly)
            {
                try
                {
                    var n = asm.GetName().Name;
                    if (n is "Xpandables.Handlers" or "Xpandables.Generators")
                        continue;
                }
                catch { }
            }

            Add(asm.Location);
        }

        // System.ComponentModel carries the type-forward for IServiceProvider, which the generated
        // mediator references. Without it the generated code fails to compile with CS1069/CS0012
        // even though the generator itself is correct.
        foreach (var name in new[] { "netstandard", "System.Runtime", "System.ComponentModel" })
        {
            try
            {
                Add(Assembly.Load(name).Location);
            }
            catch
            {
            }
        }

        return [.. refs];
    }

    private static string GetGeneratedOutput(string sourceCode)
    {
        (Compilation? compilation, GeneratorDriver? driver) = RunGenerator(sourceCode);
        driver = driver.RunGenerators(compilation);
		GeneratorDriverRunResult result = driver.GetRunResult();

        return result.Results
            .SelectMany(r => r.GeneratedSources)
            .FirstOrDefault(s => s.HintName == "Handlers.GeneratedRegistration.g.cs")
            .SourceText
            .ToString();
    }

    private static string GetGeneratedOutputForBuiltIn(string sourceCode)
    {
        (Compilation? compilation, GeneratorDriver? driver) = RunGeneratorForBuiltIn(sourceCode);
        driver = driver.RunGenerators(compilation);
		GeneratorDriverRunResult result = driver.GetRunResult();

        return result.Results
            .SelectMany(r => r.GeneratedSources)
            .FirstOrDefault(s => s.HintName == "Handlers.GeneratedRegistration.g.cs")
            .SourceText
            .ToString();
    }
}
