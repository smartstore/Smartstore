using System;
using System.Threading;
using System.Threading.Tasks;
using Autofac;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Moq;
using NUnit.Framework;
using Smartstore.Engine;
using Smartstore.Engine.Modularity;
using Smartstore.Events;
using Smartstore.Threading;

namespace Smartstore.Tests.Events;

[TestFixture]
public class EventPublisherTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task AwaitedHandlersUseCallerScopeForModuleConsumerAndParameters(bool moduleMatches)
    {
        var module = Mock.Of<IModuleDescriptor>();
        var constraint = new Mock<IModuleConstraint>();
        constraint.Setup(x => x.Matches(module, null)).Returns(moduleMatches);
        var builder = new ContainerBuilder();
        builder.RegisterType<ScopedConsumer>().Keyed<IConsumer>(typeof(ScopedConsumer)).InstancePerLifetimeScope();
        using var root = builder.Build();
        using var scope = root.BeginLifetimeScope(b => b.RegisterInstance(constraint.Object).As<IModuleConstraint>());

        var metadata = new EventConsumerMetadata { ContainerType = typeof(ScopedConsumer), ModuleDescriptor = module };
        var registry = new ConsumerRegistry([new Lazy<IConsumer, EventConsumerMetadata>(() => null, metadata)]);
        var resolver = new ConsumerResolver(Mock.Of<IApplicationContext>(x => x.IsInstalled));
        var runner = new AsyncRunner(Mock.Of<IHostApplicationLifetime>(), Mock.Of<ILifetimeScopeAccessor>());
        IEventPublisher publisher = new EventPublisher(registry, resolver, new ConsumerInvoker(resolver, runner), new HttpContextAccessor());

        await publisher.PublishAsync(new OrderPlacedEvent(), default, scope);
        await publisher.PublishAsync(new OrderShippedEvent(), default, scope);

        var consumer = (ScopedConsumer)scope.ResolveKeyed<IConsumer>(typeof(ScopedConsumer));
        constraint.Verify(x => x.Matches(module, null), Times.Exactly(2));
        Assert.That(consumer.SyncParameter, Is.SameAs(moduleMatches ? scope : null));
        Assert.That(consumer.AsyncParameter, Is.SameAs(moduleMatches ? scope : null));
    }

    [TestCase(true, TestName = "FireForgetIgnoresCallerScopeAndReturnsWhileHandlerIsPending")]
    [TestCase(false, TestName = "PublishWithoutScopePassesNullScopeAndAwaitsHandler")]
    public async Task DispatchWithoutConsumerScope(bool fireForget)
    {
        var descriptor = new ConsumerDescriptor { IsAsync = true, FireForget = fireForget };
        var message = new OrderPlacedEvent();
        var consumer = Mock.Of<IConsumer>();
        var registry = Mock.Of<IConsumerRegistry>(x => x.GetConsumers(message) == new[] { descriptor });
        var resolver = new Mock<IConsumerResolver>(MockBehavior.Strict);
        resolver.Setup(x => x.Resolve(descriptor, null)).Returns(consumer);
        var invoker = new Mock<IConsumerInvoker>(MockBehavior.Strict);
        var pending = new TaskCompletionSource();
        invoker.Setup(x => x.InvokeAsync(descriptor, consumer, It.IsAny<IConsumeContext<OrderPlacedEvent>>(), null, CancellationToken.None))
            .Returns(pending.Task);
        var publisher = new EventPublisher(registry, resolver.Object, invoker.Object, new HttpContextAccessor());
        using var scope = new ContainerBuilder().Build();

        var publish = fireForget ? publisher.PublishAsync(message, default, scope) : publisher.PublishAsync(message);
        bool completedBeforeHandler = publish.IsCompletedSuccessfully;
        pending.SetResult();
        await publish;

        invoker.VerifyAll();
        Assert.That(completedBeforeHandler, Is.EqualTo(fireForget));
    }

    private sealed class ScopedConsumer : IConsumer
    {
        public ILifetimeScope SyncParameter { get; private set; }
        public ILifetimeScope AsyncParameter { get; private set; }

        public void Handle(OrderPlacedEvent message, ILifetimeScope scope) => SyncParameter = scope;

        public async Task HandleAsync(OrderShippedEvent message, ILifetimeScope scope)
        {
            await Task.Yield();
            AsyncParameter = scope;
        }
    }
}
