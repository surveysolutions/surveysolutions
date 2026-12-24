using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using WB.Core.Infrastructure.Metrics;
using WB.Infrastructure.Native.Monitoring;
using WB.UI.Headquarters.Metrics;

namespace WB.Tests.Web.Headquarters.Metrics
{
    [TestFixture]
    [TestOf(typeof(UseMetricsExtensions))]
    public class UseMetricsExtensionsTests
    {
        [Test]
        public void when_registering_metrics_should_initialize_interview_counters_before_starting_services()
        {
            var services = new ServiceCollection();

            services.AddAppMetrics();

            var cached = CoreMetrics.StatefullInterviewsCached.Should().BeOfType<Counter>().Subject;
            CoreMetrics.StatefullInterviewCacheHit.Should().BeOfType<Counter>();
            CoreMetrics.StatefullInterviewCacheMiss.Should().BeOfType<Counter>();

            var initialValue = cached.GetSummForLabels("added");

            services.AddAppMetrics();

            CoreMetrics.StatefullInterviewsCached.Should().BeSameAs(cached);
            cached.GetSummForLabels("added").Should().Be(initialValue);
        }
    }
}
