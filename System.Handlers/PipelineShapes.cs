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
namespace System.Handlers;

/// <summary>
/// The pipeline of each request type in one container: which kinds of behaviors it has and in which order they run.
/// </summary>
/// <remarks>
/// Registrations are fixed once the container is built, so the shape computed at the first request of a type holds
/// for every later one in that container: a kind with no behavior is not resolved again, and the order of the
/// behaviors is not computed again. A singleton of the container (registered by <c>AddXMediator</c>), so two
/// containers never share shapes. Shapes are kept in an array indexed by pipeline kind, so finding one costs no lookup.
/// </remarks>
/// <param name="options">The container's pipeline options.</param>
internal sealed class PipelineShapes(HandlerOptions options)
{
	private static int s_kinds;

	private readonly Lock _gate = new();
	private PipelineShape?[] _shapes = new PipelineShape?[16];

	/// <summary>Gets the container's pipeline options.</summary>
	public HandlerOptions Options => options;

	/// <summary>Returns the shape of the pipeline kind <paramref name="kind"/>, or <see langword="null"/> before its first request.</summary>
	public PipelineShape? Find(int kind)
	{
		PipelineShape?[] shapes = Volatile.Read(ref _shapes);
		return (uint)kind < (uint)shapes.Length ? shapes[kind] : null;
	}

	/// <summary>Keeps the shape of the pipeline kind <paramref name="kind"/>.</summary>
	public void Keep(int kind, PipelineShape shape)
	{
		lock (_gate)
		{
			PipelineShape?[] shapes = _shapes;
			if (kind >= shapes.Length)
			{
				var larger = new PipelineShape?[Math.Max(kind + 1, shapes.Length * 2)];
				shapes.CopyTo(larger, 0);
				shapes = larger;
			}

			shapes[kind] = shape;
			Volatile.Write(ref _shapes, shapes);
		}
	}

	/// <summary>The index of a pipeline kind, named by its handler interface; the same in every container.</summary>
	/// <typeparam name="THandler">The handler interface of the pipeline, such as <c>IRequestHandler&lt;TRequest, TResponse&gt;</c>.</typeparam>
	internal static class Kind<THandler>
	{
		public static readonly int Index = Interlocked.Increment(ref s_kinds) - 1;
	}
}

/// <summary>The behaviors, pre-behaviors and post-behaviors of one pipeline kind.</summary>
internal sealed class PipelineShape(PipelineStage behaviors, PipelineStage pre, PipelineStage post)
{
	public PipelineStage Behaviors => behaviors;

	public PipelineStage Pre => pre;

	public PipelineStage Post => post;

	/// <summary>Gets whether the pipeline has no behavior of any kind: the request goes straight to its handler.</summary>
	public bool IsEmpty { get; } = behaviors.IsEmpty && pre.IsEmpty && post.IsEmpty;
}

/// <summary>The behaviors of one kind: their run-time types, the order they run in, and how many run before the
/// pre-behaviors.</summary>
internal sealed class PipelineStage
{
	private readonly Type[] _types;
	private readonly int[]? _order;
	private readonly int _before;
	private readonly IReadOnlyCollection<HandlerOptions.PipelineOrder> _orders;
	private readonly IReadOnlyCollection<HandlerOptions.PipelineOrder>? _defaults;
	private readonly int _boundary;

	private PipelineStage(
		Type[] types,
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		IReadOnlyCollection<HandlerOptions.PipelineOrder>? defaults,
		int boundary)
	{
		_types = types;
		_orders = orders;
		_defaults = defaults;
		_boundary = boundary;
		_order = PipelineOrdering.Order(types, orders, defaults, boundary, out _before);
	}

	/// <summary>Gets whether no behavior of this kind is registered.</summary>
	public bool IsEmpty => _types.Length == 0;

	/// <summary>Computes the stage of <paramref name="behaviors"/>, as resolved in registration order.</summary>
	/// <param name="behaviors">The behaviors, in registration order.</param>
	/// <param name="orders">The configured orders.</param>
	/// <param name="defaults">The orders a behavior falls back to.</param>
	/// <param name="boundary">The order the pre-behaviors run at (<see cref="HandlerOptions.PreBehaviorsOrder"/>);
	/// <see cref="int.MaxValue"/> for the pre- and post-behaviors themselves.</param>
	public static PipelineStage For<T>(
		T[] behaviors,
		IReadOnlyCollection<HandlerOptions.PipelineOrder> orders,
		IReadOnlyCollection<HandlerOptions.PipelineOrder>? defaults = null,
		int boundary = int.MaxValue)
		where T : class
	{
		var types = new Type[behaviors.Length];
		for (int i = 0; i < behaviors.Length; i++)
		{
			types[i] = behaviors[i].GetType();
		}

		return new PipelineStage(types, orders, defaults, boundary);
	}

	/// <summary>
	/// Returns the order of <paramref name="behaviors"/>: the stage's own when they have its types, the one of their
	/// types otherwise (a factory registration may return another type at each resolution).
	/// </summary>
	/// <param name="behaviors">The resolved behaviors, in registration order.</param>
	/// <param name="before">The number of behaviors that run before the pre-behaviors.</param>
	/// <returns>The positions in pipeline order, or <see langword="null"/> when it is the registration order.</returns>
	public int[]? OrderOf<T>(T[] behaviors, out int before)
		where T : class
	{
		if (behaviors.Length == _types.Length)
		{
			int i = 0;
			while (i < behaviors.Length && behaviors[i].GetType() == _types[i])
			{
				i++;
			}

			if (i == behaviors.Length)
			{
				before = _before;
				return _order;
			}
		}

		PipelineStage resolved = For(behaviors, _orders, _defaults, _boundary);
		before = resolved._before;
		return resolved._order;
	}
}

/// <summary>The resolved behaviors of one request, with the order each kind runs in.</summary>
internal readonly struct PipelineStages<TBehavior, TPre, TPost>(
	TBehavior[] behaviors,
	int[]? behaviorOrder,
	int before,
	TPre[] pre,
	int[]? preOrder,
	TPost[] post,
	int[]? postOrder)
	where TBehavior : class
	where TPre : class
	where TPost : class
{
	public TBehavior[] Behaviors => behaviors;

	public int[]? BehaviorOrder => behaviorOrder;

	/// <summary>Gets the number of behaviors, outermost first, that run before the pre-behaviors.</summary>
	public int Before => before;

	public int PreCount => pre.Length;

	public int PostCount => post.Length;

	public bool IsEmpty => behaviors.Length == 0 && pre.Length == 0 && post.Length == 0;

	/// <summary>Returns the behavior that runs at <paramref name="position"/> (0 is the outermost).</summary>
	public TBehavior BehaviorAt(int position) => behaviors[behaviorOrder is null ? position : behaviorOrder[position]];

	/// <summary>Returns the pre-behavior that runs at <paramref name="position"/>.</summary>
	public TPre PreAt(int position) => pre[preOrder is null ? position : preOrder[position]];

	/// <summary>Returns the post-behavior that runs at <paramref name="position"/>.</summary>
	public TPost PostAt(int position) => post[postOrder is null ? position : postOrder[position]];
}
