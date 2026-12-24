using System;
using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using Main.Core.Entities.SubEntities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Headquarters.Implementation.Repositories;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.Aggregates;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Utils;
using WB.Enumerator.Native.WebInterview;
using WB.Enumerator.Native.WebInterview.Services;
using WB.UI.Headquarters.Controllers;
using WB.UI.Headquarters.Services;
using WB.UI.Shared.Web.Services;
using WB.Infrastructure.Native.Storage.Postgre;

namespace WB.Tests.Web.Headquarters.Controllers
{
    [TestFixture]
    [TestOf(typeof(WebInterviewBinaryController))]
    public class WebInterviewBinaryControllerTests
    {
        [Test]
        public async Task when_uploading_heic_image_for_cawi_should_store_file_and_answer_question()
        {
            var questionIdentity = WB.Tests.Abc.Create.Entity.Identity(Guid.Parse("22222222-2222-2222-2222-222222222222"));
            var question = WB.Tests.Abc.Create.Entity.InterviewTreeQuestion(questionIdentity, questionType: QuestionType.Multimedia, variableName: "photo");
            var expectedFileName = AnswerUtils.GetPictureFileName(question.VariableName, questionIdentity.RosterVector, ".heic");
            var uploadedBytes = new byte[] { 1, 2, 3, 4, 5 };

            var interview = new Mock<IStatefulInterview>();
            interview.Setup(x => x.Id).Returns(interviewId);
            interview.Setup(x => x.CurrentResponsibleId).Returns(responsibleId);
            interview.Setup(x => x.AcceptsInterviewerAnswers()).Returns(true);
            interview.Setup(x => x.GetQuestion(questionIdentity)).Returns(question);

            var interviewRepository = new Mock<IStatefulInterviewRepository>();
            interviewRepository.Setup(x => x.Get(interviewId.FormatGuid())).Returns(interview.Object);

            var commandService = new Mock<ICommandService>();
            var imageStorage = new Mock<IImageFileStorage>();
            var notificationService = new Mock<IWebInterviewNotificationService>();
            var binaryServices = new Mock<IWebInterviewBinaryServices>();
            binaryServices.Setup(x => x.ImageFileStorage).Returns(imageStorage.Object);
            binaryServices.Setup(x => x.AudioFileStorage).Returns(Mock.Of<IAudioFileStorage>());
            binaryServices.Setup(x => x.AudioProcessingService).Returns(Mock.Of<IAudioProcessingService>());
            binaryServices.Setup(x => x.ImageProcessingService).Returns(Mock.Of<IImageProcessingService>());

            var controller = new WebInterviewBinaryController(
                interviewRepository.Object,
                commandService.Object,
                notificationService.Object,
                binaryServices.Object,
                NullLogger<WebInterviewBinaryController>.Instance,
                CreateUnitOfWork(), CreateAggregateRootCache(), Mock.Of<IInterviewAudioFileBackupReader>());

            var file = CreateFormFile(uploadedBytes, "photo.heic", "image/heic");

            var result = await controller.Image(interviewId, questionIdentity.Id.FormatGuid(), file);

            result.Should().BeOfType<JsonResult>()
                .Which.Value.Should().Be("ok");

            imageStorage.Verify(
                x => x.StoreInterviewBinaryData(interviewId, expectedFileName, uploadedBytes, "image/heic"),
                Times.Once);

            commandService.Verify(
                x => x.Execute(It.Is<AnswerPictureQuestionCommand>(c =>
                    c.InterviewId == interviewId
                    && c.UserId == responsibleId
                    && c.QuestionId == questionIdentity.Id
                    && c.PictureFileName == expectedFileName), It.IsAny<string>()),
                Times.Once);

            notificationService.Verify(
                x => x.MarkAnswerAsNotSaved(It.IsAny<Guid>(), It.IsAny<Identity>(), It.IsAny<Exception>()),
                Times.Never);
        }

        private static IFormFile CreateFormFile(byte[] bytes, string fileName, string contentType)
        {
            var stream = new MemoryStream(bytes);
            var file = new FormFile(stream, 0, bytes.Length, "file", fileName)
            {
                Headers = new HeaderDictionary()
            };
            file.ContentType = contentType;
            return file;
        }

        private static IUnitOfWork CreateUnitOfWork()
        {
            var query = new Mock<NHibernate.ISQLQuery>();
            query.Setup(x => x.SetInt32(It.IsAny<string>(), It.IsAny<int>())).Returns(query.Object);
            query.Setup(x => x.SetString(It.IsAny<string>(), It.IsAny<string>())).Returns(query.Object);
            query.Setup(x => x.ExecuteUpdateAsync()).ReturnsAsync(1);

            var session = new Mock<NHibernate.ISession>();
            session.Setup(x => x.CreateSQLQuery(It.IsAny<string>())).Returns(query.Object);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.SetupGet(x => x.Session).Returns(session.Object);
            return unitOfWork.Object;
        }

        private static IAggregateRootCache CreateAggregateRootCache()
        {
            var aggregateRootCache = new Mock<IAggregateRootCache>();
            aggregateRootCache
                .Setup(x => x.CreateEntry(
                    It.IsAny<Guid>(),
                    It.IsAny<Func<AggregateRootCacheItem, AggregateRootCacheItem>>(),
                    It.IsAny<TimeSpan?>()))
                .Returns((Guid id, Func<AggregateRootCacheItem, AggregateRootCacheItem> factory, TimeSpan? _) =>
                {
                    var entry = new AggregateRootCacheItem(id);
                    return factory?.Invoke(entry) ?? entry;
                });
            return aggregateRootCache.Object;
        }

        private static readonly Guid interviewId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid responsibleId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    }
}
