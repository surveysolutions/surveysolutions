using System;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Ncqrs.Domain;
using NUnit.Framework;
using WB.Core.Infrastructure.Aggregates;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.Implementation.Aggregates;

namespace WB.Tests.Integration.CommandServiceTests
{
    [TestFixture]
    internal class when_waiting_for_pending_commands_and_last_command_finishes_on_another_command_service_instance
    {
        private class BlockedCommand : ICommand
        {
            public Guid CommandIdentifier { get; private set; }
            public Guid AggregateId { get; set; }
            public ManualResetEventSlim Started { get; } = new ManualResetEventSlim();
            public ManualResetEventSlim Release { get; } = new ManualResetEventSlim();
        }

        private class Aggregate : EventSourcedAggregateRoot
        {
            public void Block(BlockedCommand command)
            {
                command.Started.Set();
                command.Release.Wait();
            }
        }

        [Test]
        public async Task should_finish_waiting()
        {
            CommandRegistry
                .Setup<Aggregate>()
                .Handles<BlockedCommand>(command => command.AggregateId, aggregate => aggregate.Block);

            var repository = Mock.Of<IEventSourcedAggregateRootRepository>(_
                => _.GetLatest(typeof(Aggregate), Moq.It.IsAny<Guid>()) == new Aggregate());

            var first = Abc.Create.Service.CommandService(repository: repository, aggregateLock: new AggregateLock());
            var second = Abc.Create.Service.CommandService(repository: repository, aggregateLock: new AggregateLock());

            var command1 = new BlockedCommand { AggregateId = Guid.NewGuid() };
            var command2 = new BlockedCommand { AggregateId = Guid.NewGuid() };

            var task1 = first.ExecuteAsync(command1, null, CancellationToken.None);
            var task2 = second.ExecuteAsync(command2, null, CancellationToken.None);
            command1.Started.Wait(TimeSpan.FromSeconds(10));
            command2.Started.Wait(TimeSpan.FromSeconds(10));

            var waiting = first.WaitPendingCommandsAsync();

            command1.Release.Set();
            await task1;
            command2.Release.Set();
            await task2;

            var finished = await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.That(finished, Is.SameAs(waiting));
        }
    }
}
