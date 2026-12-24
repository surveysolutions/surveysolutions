using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;
using WB.Infrastructure.Native.Workspaces;
using WB.UI.Headquarters.Metrics;

namespace WB.Tests.Web.Headquarters.Metrics
{
    [TestFixture]
    [TestOf(typeof(DashboardStatisticsService))]
    public class DashboardStatisticsServiceTests
    {
        [Test]
        public async Task when_collection_fails_should_log_and_resume_with_fresh_counters()
        {
            new ServiceCollection().AddAppMetrics();
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var workspaces = new Mock<IWorkspacesCache>();
            workspaces.Setup(x => x.AllEnabledWorkspaces()).Returns(new List<WorkspaceContext>());
            var logger = new Mock<ILogger<DashboardStatisticsService>>();
            var exception = new InvalidOperationException("Counter failed");
            using var service = new DashboardStatisticsService(cache, workspaces.Object, logger.Object);
            _ = service.RegisterCounter(() => throw exception);

            service.GetState();
            await service.StartAsync(CancellationToken.None);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (service.GetState() == null)
                    await Task.Delay(50, timeout.Token);

                service.ExecuteTask.IsCompleted.Should().BeFalse();
                logger.Verify(x => x.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    exception,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
            }
            finally
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await service.StopAsync(timeout.Token);
            }
        }

        [Test]
        public async Task when_stopping_during_retry_should_not_log_cancellation_as_an_error()
        {
            new ServiceCollection().AddAppMetrics();
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var logger = new Mock<ILogger<DashboardStatisticsService>>();
            var exception = new InvalidOperationException("Counter failed");
            var errorLogged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            logger.Setup(x => x.Log(
                    LogLevel.Error,
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    exception,
                    It.IsAny<Func<It.IsAnyType, Exception, string>>()))
                .Callback(() => errorLogged.TrySetResult(true));
            using var service = new DashboardStatisticsService(cache, Mock.Of<IWorkspacesCache>(), logger.Object);
            _ = service.RegisterCounter(() => throw exception);

            service.GetState();
            await service.StartAsync(CancellationToken.None);
            try
            {
                await errorLogged.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await service.StopAsync(timeout.Token);
            }

            service.ExecuteTask.IsCompleted.Should().BeTrue();
            service.ExecuteTask.IsFaulted.Should().BeFalse();
            logger.Verify(x => x.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
        }
    }
}
