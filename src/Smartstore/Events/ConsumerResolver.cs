using System.Reflection;
using Autofac;
using Smartstore.Engine;
using Smartstore.Engine.Modularity;

namespace Smartstore.Events;

public class ConsumerResolver : IConsumerResolver
{
    private readonly IApplicationContext _appContext;

    public ConsumerResolver(IApplicationContext appContext)
    {
        _appContext = appContext;
    }

    public virtual IConsumer Resolve(ConsumerDescriptor descriptor, IComponentContext consumerScope = null)
    {
        if (descriptor.ModuleDescriptor != null && !_appContext.IsInstalled)
        {
            return null;
        }

        var scope = consumerScope ?? EngineContext.Current.Scope.RequestContainer;

        if (descriptor.ModuleDescriptor != null && !scope.Resolve<IModuleConstraint>().Matches(descriptor.ModuleDescriptor, null))
        {
            return null;
        }

        return scope.ResolveKeyed<IConsumer>(descriptor.ContainerType);
    }

    public virtual object ResolveParameter(ParameterInfo p, IComponentContext c = null)
    {
        return (c ?? EngineContext.Current.Scope.RequestContainer).Resolve(p.ParameterType);
    }
}