using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Main.Core.Entities.SubEntities;
using Microsoft.AspNetCore.Mvc;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Commands.Interview;
using WB.Core.SharedKernels.DataCollection.Commands.Interview.Base;
using WB.Core.SharedKernels.DataCollection.Events.Interview.Dtos;
using WB.Core.SharedKernels.DataCollection.Exceptions;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Enumerator.Native.WebInterview.Models;

namespace WB.Enumerator.Native.WebInterview.Controllers
{
    [HandleCommandError]
    public abstract class CommandsController : ControllerBase
    {
        private const string InvalidRequestMessage = "Invalid request";
        private const string AnswerCannotBeNull = "Answer cannot be null";
        protected readonly ICommandService commandService;
        protected readonly IImageFileStorage imageFileStorage;
        protected readonly IAudioFileStorage audioFileStorage;
        protected readonly IQuestionnaireStorage questionnaireRepository;
        protected readonly IStatefulInterviewRepository statefulInterviewRepository;
        protected readonly IWebInterviewNotificationService webInterviewNotificationService;

        public CommandsController(ICommandService commandService, IImageFileStorage imageFileStorage, IAudioFileStorage audioFileStorage,
            IQuestionnaireStorage questionnaireRepository, IStatefulInterviewRepository statefulInterviewRepository,
            IWebInterviewNotificationService webInterviewNotificationService)
        {
            this.commandService = commandService;
            this.imageFileStorage = imageFileStorage;
            this.audioFileStorage = audioFileStorage;
            this.questionnaireRepository = questionnaireRepository;
            this.statefulInterviewRepository = statefulInterviewRepository;
            this.webInterviewNotificationService = webInterviewNotificationService;
        }

        protected IStatefulInterview GetInterviewOrThrow(Guid interviewId)
        {
            var interview = statefulInterviewRepository.Get(interviewId.FormatGuid());
            if (interview == null)
                throw new InterviewException($"Interview {interviewId} not found", InterviewDomainExceptionType.InterviewHardDeleted);

            return interview;
        }

        protected virtual Guid GetCommandResponsibleId(Guid interviewId)
        {
            var interview = GetInterviewOrThrow(interviewId);
            return interview.CurrentResponsibleId;
        }

        public virtual IActionResult ChangeLanguage(Guid interviewId, ChangeLanguageRequest request)
        {
            if (!ModelState.IsValid) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (request == null)
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            this.commandService.Execute(new SwitchTranslation(interviewId, request.Language, this.GetCommandResponsibleId(interviewId)));
            return Ok();
        }

        public class AnswerRequest
        {
            public string Identity { get; set; }
        }

        public class AnswerRequest<T> : AnswerRequest
        {
            public T Answer { get; set; }
        }
        
        protected bool TryGetIdentity(AnswerRequest request, out Identity identity)
        {
            identity = null;

            if (request == null || string.IsNullOrWhiteSpace(request.Identity))
            {
                return false;
            }
            
            return Identity.TryParse(request.Identity, out identity);
        }

        public virtual IActionResult AnswerTextQuestion(Guid interviewId, [FromBody] AnswerRequest<string> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            this.ExecuteQuestionCommand(new AnswerTextQuestionCommand(interviewId,
                this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer));
            return Ok();
        }

        public virtual IActionResult AnswerTextListQuestion(Guid interviewId, [FromBody] AnswerRequest<TextListAnswerRowDto[]> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerTextListQuestionCommand(interviewId,
                this.GetCommandResponsibleId(interviewId), 
                identity.Id, identity.RosterVector, 
                answerRequest.Answer.Select(row => new Tuple<decimal, string>(row.Value, row.Text)).ToArray()));
            return Ok();
        }

        public virtual IActionResult AnswerGpsQuestion(Guid interviewId, [FromBody] AnswerRequest<GpsAnswer> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerGeoLocationQuestionCommand(interviewId,
                this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer.Latitude, answerRequest.Answer.Longitude,
                answerRequest.Answer.Accuracy ?? 0, answerRequest.Answer.Altitude ?? 0, DateTimeOffset.FromUnixTimeMilliseconds(answerRequest.Answer.Timestamp ?? 0)));
            return Ok();
        }

        public virtual IActionResult AnswerDateQuestion(Guid interviewId, [FromBody] AnswerRequest<DateTime?> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (!answerRequest.Answer.HasValue)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerDateTimeQuestionCommand(interviewId,
                this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer.Value));
            return Ok();
        }

        public virtual IActionResult AnswerSingleOptionQuestion(Guid interviewId, [FromBody] AnswerRequest<int?> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (!answerRequest.Answer.HasValue)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerSingleOptionQuestionCommand(interviewId, GetCommandResponsibleId(interviewId),
                identity.Id, identity.RosterVector, answerRequest.Answer.Value));
            return Ok();
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual IActionResult AnswerLinkedSingleOptionQuestion(Guid interviewId, [FromBody] AnswerRequest<decimal[]> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerSingleOptionLinkedQuestionCommand(interviewId, GetCommandResponsibleId(interviewId),
                identity.Id, identity.RosterVector, answerRequest.Answer));
            return Ok();
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual IActionResult AnswerLinkedMultiOptionQuestion(Guid interviewId, [FromBody] AnswerRequest<decimal[][]> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });
            
            this.ExecuteQuestionCommand(new AnswerMultipleOptionsLinkedQuestionCommand(interviewId, GetCommandResponsibleId(interviewId),
                identity.Id, identity.RosterVector, answerRequest.Answer.Select(x => new RosterVector(x)).ToArray()));
            return Ok();
        }

        public virtual IActionResult AnswerMultiOptionQuestion(Guid interviewId, [FromBody] AnswerRequest<int[]> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });
            
            this.ExecuteQuestionCommand(new AnswerMultipleOptionsQuestionCommand(interviewId, GetCommandResponsibleId(interviewId),
                identity.Id, identity.RosterVector, answerRequest.Answer));
            return Ok();
        }

        public virtual IActionResult AnswerYesNoQuestion(Guid interviewId, [FromBody] AnswerRequest<InterviewYesNoAnswer[]> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            if (answerRequest.Answer == null)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });
            
            var answer = answerRequest.Answer.Select(a => new AnsweredYesNoOption(a.Value, a.Yes)).ToArray();
            this.ExecuteQuestionCommand(new AnswerYesNoQuestion(interviewId, GetCommandResponsibleId(interviewId),
                identity.Id, identity.RosterVector, answer));
            return Ok();
        }

        public virtual IActionResult AnswerIntegerQuestion(Guid interviewId, [FromBody] AnswerRequest<int?> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (!answerRequest.Answer.HasValue)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerNumericIntegerQuestionCommand(interviewId, this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer.Value));
            return Ok();
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual IActionResult AnswerDoubleQuestion(Guid interviewId, [FromBody] AnswerRequest<double?> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });
            
            if (!answerRequest.Answer.HasValue)
                return BadRequest(new { errorMessage = AnswerCannotBeNull });

            this.ExecuteQuestionCommand(new AnswerNumericRealQuestionCommand(interviewId, this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer.Value));
            return Ok();
        }

        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual IActionResult AnswerQRBarcodeQuestion(Guid interviewId, [FromBody] AnswerRequest<string> answerRequest)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(answerRequest, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            this.ExecuteQuestionCommand(new AnswerQRBarcodeQuestionCommand(interviewId,
                this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, answerRequest.Answer));
            return Ok();
        }

        public class RemoveAnswerRequest : AnswerRequest
        {
        }

        [ObservingNotAllowed]
        public virtual async Task<IActionResult> RemoveAnswer(Guid interviewId, RemoveAnswerRequest request)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(request, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            string fileName = null;
            QuestionType? questionType = null;
            var operationLock = InterviewFileOperationLocks.Get(interviewId);

            try
            {
                await operationLock.WaitAsync(() => this.AcquireDistributedFileOperationLockAsync(interviewId));
                try
                {
                    var interview = statefulInterviewRepository.Get(interviewId.FormatGuid());
                    var questionnaire = questionnaireRepository.GetQuestionnaire(interview.QuestionnaireIdentity, null);
                    questionType = questionnaire.GetQuestionType(identity.Id);

                    if (questionType == QuestionType.Multimedia)
                    {
                        fileName = interview.GetMultimediaQuestion(identity)?.GetAnswer()?.FileName;
                    }
                    else if (questionType == QuestionType.Audio)
                    {
                        fileName = interview.GetAudioQuestion(identity)?.GetAnswer()?.FileName;
                    }
                }
                catch (Exception e)
                {
                    Trace.TraceError("Failed to clean up removed answer binary for interview {0}: {1}",
                        interviewId, e);
                    webInterviewNotificationService.MarkAnswerAsNotSaved(interviewId, identity, e);
                    return Ok();
                }

                var command = new RemoveAnswerCommand(interviewId, GetCommandResponsibleId(interviewId), identity);
                var answerRemoved = true;
                Exception commandExecutionException = null;
                try
                {
                    commandService.Execute(command);
                }
                catch (InterviewException ie) when (ie.ExceptionType == InterviewDomainExceptionType.AssignmentLimitReached)
                {
                    webInterviewNotificationService.ReloadInterview(command.InterviewId);
                    answerRemoved = false;
                    commandExecutionException = ie;
                }
                catch (Exception e)
                {
                    answerRemoved = false;
                    commandExecutionException = e;
                }

                if (!answerRemoved && !string.IsNullOrEmpty(fileName))
                {
                    answerRemoved = this.GetStoredBinaryFileName(interviewId, identity, questionType) == null;
                }

                if (answerRemoved && !string.IsNullOrEmpty(fileName))
                {
                    try
                    {
                        if (questionType == QuestionType.Multimedia)
                        {
                            await this.imageFileStorage.RemoveInterviewBinaryData(interviewId, fileName);
                        }
                        else if (questionType == QuestionType.Audio)
                        {
                            await this.audioFileStorage.RemoveInterviewBinaryData(interviewId, fileName);
                        }
                    }
                    catch (Exception e)
                    {
                        Trace.TraceError("Failed to clean up removed answer binary for interview {0}: {1}",
                            interviewId, e);
                    }
                }

                if (!answerRemoved && commandExecutionException != null)
                    webInterviewNotificationService.MarkAnswerAsNotSaved(interviewId, identity, commandExecutionException);
            }
            finally
            {
                operationLock.Dispose();
            }

            return Ok();
        }

        [ObservingNotAllowed]
        public abstract IActionResult CompleteInterview(Guid interviewId, CompleteInterviewRequest completeInterviewRequest);
        
        [ObservingNotAllowed]
        public abstract IActionResult PrepareCompleteInterview(Guid interviewId);

        public class NewCommentRequest : AnswerRequest
        {
            public string Comment { get; set; }
        }

        [ObservingNotAllowed]
        [SuppressMessage("ReSharper", "UnusedMember.Global", Justification = "Used by HqApp @store.actions.js")]
        public virtual IActionResult SendNewComment(Guid interviewId, NewCommentRequest request)
        {
            if (!ModelState.IsValid) return BadRequest(new { errorMessage = InvalidRequestMessage });
            if (!TryGetIdentity(request, out var identity)) 
                return BadRequest(new { errorMessage = InvalidRequestMessage });

            var command = new CommentAnswerCommand(interviewId, this.GetCommandResponsibleId(interviewId), identity.Id, identity.RosterVector, request.Comment);

            this.commandService.Execute(command);
            return Ok();
        }

        [ObservingNotAllowed]
        protected bool ExecuteQuestionCommand(QuestionCommand command)
        {
            try
            {
                commandService.Execute(command);
                return true;
            }
            catch (InterviewException ie) when (ie.ExceptionType == InterviewDomainExceptionType.AssignmentLimitReached)
            {
                webInterviewNotificationService.ReloadInterview(command.InterviewId);
                return false;
            }
            catch (Exception e)
            {
                webInterviewNotificationService.MarkAnswerAsNotSaved(command.InterviewId, command.Question, e);
                return false;
            }
        }

        private string GetStoredBinaryFileName(Guid interviewId, Identity identity, QuestionType? questionType)
        {
            if (questionType == null)
                return null;

            var interview = this.statefulInterviewRepository.Get(interviewId.FormatGuid());
            return questionType switch
            {
                QuestionType.Multimedia => interview.GetMultimediaQuestion(identity)?.GetAnswer()?.FileName,
                QuestionType.Audio => interview.GetAudioQuestion(identity)?.GetAnswer()?.FileName,
                _ => null
            };
        }

        protected virtual Task AcquireDistributedFileOperationLockAsync(Guid interviewId) => Task.CompletedTask;
    }
}
