using System;
using System.Threading.Tasks;
using WB.Core.Infrastructure;
using WB.Core.Infrastructure.Aggregates;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.UI.Headquarters.Controllers;

internal static class DistributedInterviewFileOperationLock
{
    private const int LockClass = 721043;

    public static async Task AcquireAsync(
        IUnitOfWork unitOfWork,
        IAggregateRootCache aggregateRootCache,
        Guid interviewId)
    {
        await unitOfWork.Session.CreateSQLQuery(
                "select pg_advisory_xact_lock(:lockClass, hashtext(:interviewId))")
            .SetInt32("lockClass", LockClass)
            .SetString("interviewId", interviewId.ToString("N"))
            .ExecuteUpdateAsync();

        aggregateRootCache.EvictAggregateRoot(interviewId);
    }
}
