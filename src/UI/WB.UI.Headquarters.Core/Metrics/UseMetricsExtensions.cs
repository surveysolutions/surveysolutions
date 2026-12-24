using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Prometheus;
using WB.Core.BoundedContexts.Headquarters.CompletedEmails;
using WB.Core.BoundedContexts.Headquarters.Implementation.Synchronization;
using WB.Infrastructure.Native.Monitoring;
using WB.Infrastructure.Native.Storage.Postgre;
using WB.UI.Headquarters.Configs;
using WB.UI.Shared.Web.Extensions;

namespace WB.UI.Headquarters.Metrics
{
    public static class UseMetricsExtensions
    {
        public static void AddAppMetrics(this IServiceCollection services)
        {
            // CoreMetrics counters are initialized by the CommonMetrics static constructor.
            RuntimeHelpers.RunClassConstructor(typeof(CommonMetrics).TypeHandle);

            services.AddHostedService<PushGatewayMetricsPusher>();
            services.AddHostedService<NpgsqlMetricsCollectionService>();

            services.AddHostedService<IDashboardStatisticsService, DashboardStatisticsService>();
            
            services.AddTransient<IOnDemandCollector, DatabaseStatsCollector>();
            services.AddTransient<IOnDemandCollector, NHibernateStatsCollector>();
            services.AddTransient<IOnDemandCollector, ThreadPoolStatsCollector>();
        }
  
        public static void UseAppMetrics(this IApplicationBuilder app, IConfiguration configuration)
        {
            var metricsConfig = configuration.MetricsConfiguration().Get<MetricsConfig>();
            var logger = app.ApplicationServices.GetRequiredService<ILogger<MetricsRegistry>>();

            var collectors = app.ApplicationServices.GetServices<IOnDemandCollector>();

            MetricsRegistry.Instance.RegisterOnDemandCollectors(collectors.ToArray());

            app.UseMiddleware<HeadquartersHttpMetricsMiddleware>();
          
            if (metricsConfig.UseMetricsEndpoint)
            {
                app.UseMetricServer();
                logger.LogInformation("Metrics server started");
            }
        }
    }
}
