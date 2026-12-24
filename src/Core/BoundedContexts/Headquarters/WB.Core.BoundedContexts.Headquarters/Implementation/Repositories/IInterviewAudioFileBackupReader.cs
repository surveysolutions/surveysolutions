using System;
using System.Threading.Tasks;

namespace WB.Core.BoundedContexts.Headquarters.Implementation.Repositories;

public interface IInterviewAudioFileBackupReader
{
    Task<InterviewAudioFileBackup> GetInterviewAudioFileBackupAsync(Guid interviewId, string fileName);
}

public sealed record InterviewAudioFileBackup(byte[] Data, string ContentType);
