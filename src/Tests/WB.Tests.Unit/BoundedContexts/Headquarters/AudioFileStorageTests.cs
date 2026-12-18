using System;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Implementation.Repositories;
using WB.Core.Infrastructure.PlainStorage;

namespace WB.Tests.Unit.BoundedContexts.Headquarters;

[TestFixture]
[TestOf(typeof(AudioFileStorage))]
public class AudioFileStorageTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void when_storing_audio_should_update_existing_entity_or_create_one(bool exists)
    {
        var interviewId = Guid.NewGuid();
        const string fileName = "audio.aac";
        var fileId = $"{interviewId}#{fileName}";
        var existing = exists ? new AudioFile { Id = fileId } : null;
        var accessor = new Mock<IPlainStorageAccessor<AudioFile>>();
        accessor.Setup(x => x.GetById(fileId)).Returns(existing);
        AudioFile stored = null;
        accessor.Setup(x => x.Store(It.IsAny<AudioFile>(), fileId))
            .Callback<AudioFile, object>((file, _) => stored = file);
        var bytes = new byte[] { 1, 2, 3 };

        new AudioFileStorage(accessor.Object).StoreInterviewBinaryData(interviewId, fileName, bytes, "audio/webm");

        Assert.That(stored, Is.Not.Null);
        if (exists)
            Assert.That(stored, Is.SameAs(existing));
        Assert.That(stored.Id, Is.EqualTo(fileId));
        Assert.That(stored.InterviewId, Is.EqualTo(interviewId));
        Assert.That(stored.FileName, Is.EqualTo(fileName));
        Assert.That(stored.Data, Is.SameAs(bytes));
        Assert.That(stored.ContentType, Is.EqualTo("audio/webm"));
    }
}
