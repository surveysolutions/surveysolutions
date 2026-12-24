using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using WB.Core.BoundedContexts.Headquarters.Implementation.Repositories;
using WB.Core.BoundedContexts.Headquarters.Storage;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.Aggregates;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.Exceptions;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Exceptions;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.Utils;
using WB.Enumerator.Native.WebInterview;
using WB.Infrastructure.Native.Storage.Postgre;
using WB.UI.Headquarters.Filters;
using WB.UI.Headquarters.Services;

namespace WB.UI.Headquarters.Controllers
{
    [TypeFilter(typeof(WebInterviewErrorFilterAttribute))]
    [WebInterviewAuthorize]
    public class WebInterviewBinaryController : Controller
    {
        private readonly IStatefulInterviewRepository statefulInterviewRepository;
        private readonly ICommandService commandService;
        private readonly IWebInterviewNotificationService webInterviewNotificationService;
        private readonly IWebInterviewBinaryServices binaryServices;
        private readonly ILogger<WebInterviewBinaryController> logger;
        private readonly IUnitOfWork unitOfWork;
        private readonly IAggregateRootCache aggregateRootCache;
        private readonly IInterviewAudioFileBackupReader audioFileBackupReader;
        public WebInterviewBinaryController(
            IStatefulInterviewRepository statefulInterviewRepository, 
            ICommandService commandService,
            IWebInterviewNotificationService webInterviewNotificationService, 
            IWebInterviewBinaryServices binaryServices,
            ILogger<WebInterviewBinaryController> logger,
            IUnitOfWork unitOfWork,
            IAggregateRootCache aggregateRootCache,
            IInterviewAudioFileBackupReader audioFileBackupReader)
        {
            this.statefulInterviewRepository = statefulInterviewRepository;
            this.commandService = commandService;
            this.webInterviewNotificationService = webInterviewNotificationService;
            this.binaryServices = binaryServices;
            this.logger = logger;
            this.unitOfWork = unitOfWork;
            this.aggregateRootCache = aggregateRootCache;
            this.audioFileBackupReader = audioFileBackupReader;
        }

        [HttpPost]
        public async Task<ActionResult> Audio(Guid id, [FromForm] string questionId, [FromForm] string duration, [FromForm] IFormFile file)
        {
            IStatefulInterview interview = this.statefulInterviewRepository.Get(id.FormatGuid());

            var questionIdentity = Identity.Parse(questionId);
            InterviewTreeQuestion question = interview.GetQuestion(questionIdentity);

            if (!interview.AcceptsInterviewerAnswers() && question.IsAudio)
            {
                return this.Json("fail");
            }
            
            AnswerAudioQuestionCommand command = null;
            var uploadLock = InterviewFileOperationLocks.Get(interview.Id);
            string fileName = null;
            string previousFileName = null;
            byte[] previousFileData = null;
            string previousFileContentType = null;
            var hadPreviousFile = false;
            var fileWriteAttempted = false;
            var commandExecutionStarted = false;
            var audioDuration = TimeSpan.Zero;
            try
            {
                await uploadLock.WaitAsync(() =>
                    DistributedInterviewFileOperationLock.AcquireAsync(this.unitOfWork, this.aggregateRootCache, interview.Id));
                interview = this.statefulInterviewRepository.Get(id.FormatGuid());
                question = interview.GetQuestion(questionIdentity);
                await using var ms = new MemoryStream();

                await file.CopyToAsync(ms);
                byte[] bytes = ms.ToArray();

                string contentType = file.ContentType;
                
                fileName = $@"{question.VariableName}__{questionIdentity.RosterVector}.aac";
                previousFileName = interview.GetAudioQuestion(questionIdentity)?.GetAnswer()?.FileName;
                hadPreviousFile = !string.IsNullOrEmpty(previousFileName);
                if (hadPreviousFile)
                {
                    var previousFile = await this.audioFileBackupReader
                        .GetInterviewAudioFileBackupAsync(id, previousFileName);
                    if (previousFile != null)
                    {
                        previousFileData = previousFile.Data;
                        previousFileContentType = previousFile.ContentType;
                    }
                }

                if(contentType is "audio/wav" or "audio/x-wav")
                {
                    var audioInfo = await this.binaryServices.AudioProcessingService.CompressAudioFileAsync(bytes, contentType);
                    fileWriteAttempted = true;
                    binaryServices.AudioFileStorage.StoreInterviewBinaryData(id, fileName, audioInfo.Binary, audioInfo.MimeType);
                    audioDuration = audioInfo.Duration == TimeSpan.Zero 
                        ? (Double.TryParse(duration, out var dur) ? TimeSpan.FromSeconds(dur) : TimeSpan.Zero)
                        : audioInfo.Duration;
                }
                else
                {
                    fileWriteAttempted = true;
                    binaryServices.AudioFileStorage.StoreInterviewBinaryData(id, fileName, bytes, file.ContentType);
                    audioDuration = (Double.TryParse(duration, out var dur)
                        ? TimeSpan.FromSeconds(dur)
                        : TimeSpan.Zero);
                }
                command = new AnswerAudioQuestionCommand(interview.Id,
                    interview.CurrentResponsibleId, questionIdentity.Id, questionIdentity.RosterVector,
                    fileName, 
                    audioDuration);

                commandExecutionStarted = true;
                this.commandService.Execute(command);
            }
            catch (InterviewException e)
            {
                if (fileWriteAttempted)
                {
                    await this.binaryServices.AudioFileStorage.RemoveInterviewBinaryData(id, fileName);
                    if (hadPreviousFile && previousFileData != null && previousFileName != null && previousFileContentType != null)
                    {
                        this.binaryServices.AudioFileStorage.StoreInterviewBinaryData(id, previousFileName, previousFileData,
                            previousFileContentType);
                    }
                }

                webInterviewNotificationService.MarkAnswerAsNotSaved(id, questionIdentity, e);
                throw;
            }
            catch (Exception e)
            {
                var savedQuestion = commandExecutionStarted
                    ? this.statefulInterviewRepository.Get(id.FormatGuid())?.GetAudioQuestion(questionIdentity)
                    : null;
                var savedAnswer = savedQuestion?.GetAnswer();

                var answerSaved = savedAnswer != null
                    && string.Equals(savedAnswer.FileName, fileName, StringComparison.Ordinal)
                    && command != null
                    && savedQuestion.AnswerTime?.UtcDateTime == command.OriginDate.UtcDateTime;

                if (fileWriteAttempted && !answerSaved)
                {
                    await this.binaryServices.AudioFileStorage.RemoveInterviewBinaryData(id, fileName);
                    if (hadPreviousFile && previousFileData != null && previousFileName != null && previousFileContentType != null)
                    {
                        this.binaryServices.AudioFileStorage.StoreInterviewBinaryData(id, previousFileName, previousFileData,
                            previousFileContentType);
                    }
                }

                if (!answerSaved)
                    webInterviewNotificationService.MarkAnswerAsNotSaved(id, questionIdentity, e);
                throw;
            }
            finally
            {
                uploadLock.Dispose();
            }
            return this.Json("ok");
        }

        [HttpPost]
        public async Task<ActionResult> Image(Guid id, [FromForm] string questionId, [FromForm] IFormFile file)
        {
            IStatefulInterview interview = this.statefulInterviewRepository.Get(id.FormatGuid());

            var questionIdentity = Identity.Parse(questionId);
            var question = interview.GetQuestion(questionIdentity);

            if (!interview.AcceptsInterviewerAnswers() && question.IsMultimedia)
            {
                return this.Json("fail");
            }

            string filename = null;
            string oldFileName = null;
            AnswerPictureQuestionCommand command = null;
            var answerSaved = false;
            byte[] oldFileData = null;
            var sameLogicalFileName = false;
            var fileWriteAttempted = false;
            var commandExecutionStarted = false;
            var uploadLock = InterviewFileOperationLocks.Get(interview.Id);

            try
            {
                await uploadLock.WaitAsync(() =>
                    DistributedInterviewFileOperationLock.AcquireAsync(this.unitOfWork, this.aggregateRootCache, interview.Id));
                interview = this.statefulInterviewRepository.Get(id.FormatGuid());
                oldFileName = interview.GetMultimediaQuestion(questionIdentity)?.GetAnswer()?.FileName;

                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                var extension = Path.GetExtension(file.FileName);
                if (string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase))
                    ValidateSvg(ms);
                else
                    this.binaryServices.ImageProcessingService.Validate(ms.ToArray());

                filename = AnswerUtils.GetPictureFileName(question.VariableName, questionIdentity.RosterVector, extension);
                var responsibleId = interview.CurrentResponsibleId;

                sameLogicalFileName = !string.IsNullOrEmpty(oldFileName) &&
                    this.binaryServices.ImageFileStorage.IsEquivalentFileName(oldFileName, filename);
                if (sameLogicalFileName)
                {
                    oldFileData = await this.binaryServices.ImageFileStorage.GetInterviewBinaryDataAsync(interview.Id, oldFileName);
                }

                fileWriteAttempted = true;
                this.binaryServices.ImageFileStorage.StoreInterviewBinaryData(interview.Id, filename, ms.ToArray(), file.ContentType);
                command = new AnswerPictureQuestionCommand(interview.Id,
                    responsibleId, questionIdentity.Id, questionIdentity.RosterVector, filename);
                commandExecutionStarted = true;
                this.commandService.Execute(command);
                answerSaved = true;

                await this.TryCleanupReplacedPictureFile(interview.Id, oldFileName, filename);
            }
            catch (Exception e)
            {
                var savedAnswer = commandExecutionStarted
                    ? this.statefulInterviewRepository.Get(id.FormatGuid())?.GetMultimediaQuestion(questionIdentity)?.GetAnswer()
                    : null;

                answerSaved = savedAnswer != null
                    && string.Equals(savedAnswer.FileName, filename, StringComparison.Ordinal)
                    && command != null
                    && savedAnswer.AnswerTimeUtc == command.OriginDate.UtcDateTime;

                if (answerSaved)
                {
                    await this.TryCleanupReplacedPictureFile(interview.Id, oldFileName, filename);
                }
                else if (filename != null)
                {
                    if (sameLogicalFileName)
                    {
                        if (oldFileData != null)
                        {
                            await this.binaryServices.ImageFileStorage.RemoveInterviewBinaryData(interview.Id, filename);
                            this.binaryServices.ImageFileStorage.StoreInterviewBinaryData(interview.Id, oldFileName, oldFileData,
                                ContentTypeHelper.GetImageContentType(oldFileName));
                        }
                        else if (fileWriteAttempted)
                        {
                            await this.binaryServices.ImageFileStorage.RemoveInterviewBinaryData(interview.Id, filename);
                        }
                    }
                    else
                    {
                        await this.binaryServices.ImageFileStorage.RemoveInterviewBinaryData(interview.Id, filename);
                    }
                }

                if (!answerSaved)
                    webInterviewNotificationService.MarkAnswerAsNotSaved(id, questionIdentity, e);
                throw;
            }
            finally
            {
                uploadLock.Dispose();
            }
            return this.Json("ok");
        }

        private static void ValidateSvg(Stream stream)
        {
            try
            {
                stream.Position = 0;
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 30 * 1024 * 1024
                });
                reader.MoveToContent();
                if (reader.LocalName != "svg" || reader.NamespaceURI != "http://www.w3.org/2000/svg")
                    throw new InvalidImageException("Image format is not supported");
                while (reader.Read()) { }
            }
            catch (XmlException e)
            {
                throw new InvalidImageException("Image format is not supported", e);
            }
        }

        private async Task TryCleanupReplacedPictureFile(Guid interviewId, string oldFileName, string fileName)
        {
            try
            {
                if (!string.IsNullOrEmpty(oldFileName) &&
                    !string.Equals(oldFileName, fileName, StringComparison.Ordinal) &&
                    !this.binaryServices.ImageFileStorage.IsEquivalentFileName(oldFileName, fileName))
                {
                    await this.binaryServices.ImageFileStorage.RemoveInterviewBinaryData(interviewId, oldFileName);
                }
            }
            catch (Exception cleanupException)
            {
                this.logger.LogError(cleanupException,
                    "Failed to clean up replaced picture files for interview {InterviewId}", interviewId);
            }
        }

    }
}
