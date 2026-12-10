#nullable enable

using System.Reflection;
using Autofac;

namespace Smartstore.Events;

/// <summary>
/// Resolves the concrete <see cref="IConsumer"/> class instance which contains
/// the requested consumer.
/// </summary>
public interface IConsumerResolver
{
    /// <summary>
    /// Checks module constraints and resolves the consumer from <paramref name="consumerScope"/>, or the
    /// ambient scope when null. Returns null when the consumer's module is unavailable.
    /// </summary>
    IConsumer? Resolve(ConsumerDescriptor descriptor, IComponentContext? consumerScope = null);

    object ResolveParameter(ParameterInfo p, IComponentContext? c = null);
}