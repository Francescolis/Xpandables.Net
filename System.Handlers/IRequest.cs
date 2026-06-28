using System.Diagnostics.CodeAnalysis;

namespace System.Handlers;

/// <summary>
/// Base marker interface for all request types.
/// </summary>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequestBase { }

/// <summary>
/// Represents a void request marker interface.
/// </summary>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequest : IRequestBase { }

/// <summary>
/// Represents a request that returns a response of the specified type when processed.
/// </summary>
/// <typeparam name="TResponse">The type of the response produced by the request.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequest<out TResponse> : IRequestBase;

/// <summary>
/// Represents a stream request that returns an <see cref="Collections.Generic.IAsyncEnumerable{T}"/> of the specified type when processed.
/// </summary>
/// <typeparam name="TResponse">The type of the items produced by the request stream.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IStreamRequest<out TResponse> : IRequestBase;

/// <summary>
/// Represents a paged stream request that returns an <see cref="Collections.Generic.IAsyncPagedEnumerable{T}"/> of the specified type.
/// </summary>
/// <typeparam name="TResponse">The type of the items produced by the paged stream.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IStreamPagedRequest<out TResponse> : IRequestBase;
