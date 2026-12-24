using System;
using System.Linq;
using Humanizer;
using Main.Core.Entities.SubEntities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WB.Core.BoundedContexts.Headquarters;
using WB.Core.BoundedContexts.Headquarters.CalendarEvents;
using WB.Core.BoundedContexts.Headquarters.Invitations;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.BoundedContexts.Headquarters.Views;
using WB.Core.BoundedContexts.Headquarters.Views.Interview;
using WB.Core.BoundedContexts.Headquarters.Views.InterviewHistory;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Core.SharedKernels.DataCollection.ValueObjects.Interview;
using WB.Core.SharedKernels.Questionnaire.Documents;
using WB.Core.SharedKernels.SurveyManagement.Web.Models;
using WB.UI.Headquarters.Filters;

namespace WB.Core.SharedKernels.SurveyManagement.Web.Controllers
{
    [Authorize(Roles = "Administrator, Headquarter, Supervisor")]
    public class InterviewController : Controller
    {
        private readonly IAuthorizedUser authorizedUser;
        private readonly IInterviewHistoryFactory interviewHistoryViewFactory;
        private readonly IAllInterviewsFactory interviewSummaryViewFactory;
        private readonly IStatefulInterviewRepository statefulInterviewRepository;
        private readonly IQuestionnaireStorage questionnaireRepository;
        private readonly ICalendarEventService calendarEventService;
        private readonly IWebInterviewLinkProvider webInterviewLinkProvider;


        public InterviewController(IAuthorizedUser authorizedUser,
            IAllInterviewsFactory interviewSummaryViewFactory,
            IInterviewHistoryFactory interviewHistoryViewFactory,
            IStatefulInterviewRepository statefulInterviewRepository, 
            IQuestionnaireStorage questionnaireRepository, 
            ICalendarEventService calendarEventService,
            IWebInterviewLinkProvider webInterviewLinkProvider)
        {
            this.authorizedUser = authorizedUser;
            this.interviewSummaryViewFactory = interviewSummaryViewFactory;
            this.interviewHistoryViewFactory = interviewHistoryViewFactory;
            this.statefulInterviewRepository = statefulInterviewRepository;
            this.questionnaireRepository = questionnaireRepository;
            this.calendarEventService = calendarEventService;
            this.webInterviewLinkProvider = webInterviewLinkProvider;
        }

        private bool CurrentUserCanAccessInterview(InterviewSummary interviewSummary)
        {
            if (interviewSummary == null)
                return false;

            if (this.authorizedUser.IsHeadquarter || this.authorizedUser.IsAdministrator)
                return true;

            if (this.authorizedUser.IsSupervisor && this.authorizedUser.Id == interviewSummary.SupervisorId)
            {
                var hasSupervisorAccessToInterview = interviewSummary.Status == InterviewStatus.InterviewerAssigned
                                                    || interviewSummary.Status == InterviewStatus.SupervisorAssigned
                                                    || interviewSummary.Status == InterviewStatus.Completed
                                                    || interviewSummary.Status == InterviewStatus.RejectedBySupervisor
                                                    || interviewSummary.Status == InterviewStatus.RejectedByHeadquarters;

                if (hasSupervisorAccessToInterview)
                    return true;

            }

            return false;
        }

        [ActivePage(MenuItem.Docs)]
        [Route("Interview/Review/{id:guid}")]
        [Route("Interview/Review/{id:guid}/Cover")]
        [ExtraHeaderPermissions(HeaderPermissionType.Google)]
        public ActionResult Cover(Guid id)
        {
            var interviewId = id.FormatGuid();
            var interview = this.statefulInterviewRepository.Get(interviewId);
            if(interview == null)
                return NotFound();
            
            var questionnaire = this.questionnaireRepository.GetQuestionnaire(interview.QuestionnaireIdentity, null);
            if(questionnaire == null)
                return NotFound();

            if (questionnaire.GetPrefilledEntities().Any()
                || !string.IsNullOrEmpty(interview.SupervisorRejectComment)
                || interview.GetAllCommentedEnabledQuestions().Any())
            {
                if (questionnaire.IsCoverPageSupported)
                {
                    return RedirectToAction("Review", new{ id = interviewId, url = questionnaire.CoverPageSectionId.FormatGuid()});
                }

                return Review(id, null);
            }

            var firstDisplayedSection = interview.GetAllGroupsAndRostersInDisplayOrder()
                .FirstOrDefault(x => !x.IsDisabled() && !questionnaire.IsCoverPage(x.Identity.Id));

            return RedirectToAction("Review", new
            {
                id = interviewId,
                url = firstDisplayedSection?.Identity.ToString() ?? questionnaire.GetFirstSectionId().FormatGuid()
            });
        }        

        [ActivePage(MenuItem.Docs)]
        [Route("Interview/Review/{id}/Section/{url}")]
        [ExtraHeaderPermissions(HeaderPermissionType.Google)]
        public ActionResult Review(Guid id, string url)
        {
            InterviewSummary interviewSummary = this.interviewSummaryViewFactory.Load(id);
            bool isAccessAllowed = CurrentUserCanAccessInterview(interviewSummary);

            if (!isAccessAllowed)
                return NotFound();

            this.statefulInterviewRepository.Get(id.FormatGuid()); // put questionnaire to cache.
            var questionnaire = this.questionnaireRepository.GetQuestionnaireDocument(QuestionnaireIdentity.Parse(interviewSummary.QuestionnaireIdentity));

            ViewBag.SpecificPageCaption = interviewSummary.Key;
            ViewBag.ExcludeMarkupSpecific = true;

            return View("Review", new InterviewReviewModel(this.GetApproveReject(interviewSummary))
            {
                Id = id.FormatGuid(),
                CommandsUrl = Url.Action("ExecuteCommands", "CommandApi"),
                CoverPageId = questionnaire.IsCoverPageSupported ? questionnaire.CoverPageSectionId.FormatGuid() : String.Empty,
                Key = interviewSummary.Key,
                LastUpdatedAtUtc = interviewSummary.UpdateDate,
                StatusName = interviewSummary.Status.ToLocalizeString(),
                Responsible = interviewSummary.ResponsibleName,
                Supervisor = interviewSummary.SupervisorName,
                AssignmentId = interviewSummary.AssignmentId,
                QuestionnaireTitle = interviewSummary.QuestionnaireTitle,
                QuestionnaireVersion = interviewSummary.QuestionnaireVersion,
                InterviewDuration = interviewSummary.InterviewDuration?.Humanize(),
                ResponsibleRole = interviewSummary.ResponsibleRole.ToString(),
                ResponsibleProfileUrl = interviewSummary.ResponsibleRole == UserRoles.Interviewer ?
                                            Url.Action("Profile", "Interviewer", new { id = interviewSummary.ResponsibleId }) :
                                            "javascript:void(0);",
                InterviewsUrl = Url.Action("Index", "Interviews"),
                PdfUrl = Url.Action("Pdf", "InterviewsPublicApi", new{ id = id }),
                CalendarEvent = GetCalendarEventOrNull(id),
                InterviewMode = interviewSummary.InterviewMode,
                WebInterviewUrl = webInterviewLinkProvider.WebInterviewRequestLink((interviewSummary.AssignmentId ?? 0).ToString(), id.ToString()),
                AssignmentDetailsUrl = interviewSummary.AssignmentId.HasValue 
                    ? Url.Action("Index", "Assignments", new { id = interviewSummary.AssignmentId.Value })
                    : "javascript:void(0);",
                
                IsSupervisor = this.authorizedUser.IsSupervisor,
                IsObserving = this.authorizedUser.IsObserving,
                ReceivedByInterviewerAtUtc = interviewSummary.ReceivedByInterviewerAtUtc, 
                CanBeReassigned = interviewSummary.Status == InterviewStatus.SupervisorAssigned
                                  || interviewSummary.Status == InterviewStatus.InterviewerAssigned
                                  || interviewSummary.Status == InterviewStatus.Completed
                                  || interviewSummary.Status == InterviewStatus.RejectedBySupervisor
                                  || interviewSummary.Status == InterviewStatus.RejectedByHeadquarters,
                
                CanBeUnapprovedByHQ = interviewSummary.Status == InterviewStatus.ApprovedByHeadquarters,
                CanBeDeleted = (interviewSummary.Status == InterviewStatus.Created
                                || interviewSummary.Status == InterviewStatus.SupervisorAssigned
                                || interviewSummary.Status == InterviewStatus.InterviewerAssigned
                                || interviewSummary.Status == InterviewStatus.SentToCapi)
                               && !interviewSummary.ReceivedByInterviewerAtUtc.HasValue
                               && !interviewSummary.WasCompleted,
                
                CanChangeToCapi = !authorizedUser.IsInterviewer 
                                  && interviewSummary.InterviewMode == InterviewMode.CAWI
                                  && (interviewSummary.Status == InterviewStatus.Created 
                                      || interviewSummary.Status == InterviewStatus.SupervisorAssigned
                                      || interviewSummary.Status == InterviewStatus.InterviewerAssigned
                                      || interviewSummary.Status == InterviewStatus.RejectedBySupervisor
                                      || interviewSummary.Status == InterviewStatus.Restarted),
                
                CanChangeToCawi = !authorizedUser.IsInterviewer 
                                  && interviewSummary.InterviewMode != InterviewMode.CAWI
                                  &&(interviewSummary.Status == InterviewStatus.Created
                                      || interviewSummary.Status == InterviewStatus.SupervisorAssigned
                                      || interviewSummary.Status == InterviewStatus.InterviewerAssigned
                                      || interviewSummary.Status == InterviewStatus.RejectedBySupervisor
                                      || interviewSummary.Status == InterviewStatus.Restarted),
                
                Api = new
                {
                    Responsible = this.authorizedUser.IsSupervisor
                        ? Url.Action("InterviewersCombobox", "Teams")
                        : Url.Action("ResponsiblesCombobox", "Teams"),
                }
            });
        }

        private CalendarEventView GetCalendarEventOrNull(Guid id)
        {
            var ce = calendarEventService.GetActiveCalendarEventForInterviewId(id);
            return ce == null
                ? null
                : new CalendarEventView()
                {
                    StartUtc = ce.Start.ToDateTimeUtc(),
                    StartTimezone = ce.Start.Zone.Id,
                    Comment = ce.Comment
                };
        }

        private ApproveRejectAllowed GetApproveReject(InterviewSummary interviewSummary)
        {
            ApproveRejectAllowed approveRejectAllowed = new ApproveRejectAllowed();
            approveRejectAllowed.InterviewersListUrl = 
                this.authorizedUser.IsAdministrator || this.authorizedUser.IsHeadquarter
                ? Url.Action("ResponsiblesCombobox", "Teams")
                : Url.Action("InterviewersCombobox", "Teams");

            if(!this.authorizedUser.IsObserving)
            {
                approveRejectAllowed.HqOrAdminUnapproveAllowed = interviewSummary.Status == InterviewStatus.ApprovedByHeadquarters &&
                                                                 (authorizedUser.IsHeadquarter || authorizedUser.IsAdministrator);
                approveRejectAllowed.HqOrAdminRejectAllowed = (interviewSummary.Status == InterviewStatus.Completed ||
                                                               interviewSummary.Status == InterviewStatus.ApprovedBySupervisor) &&
                                                              (authorizedUser.IsHeadquarter || authorizedUser.IsAdministrator);
                approveRejectAllowed.SupervisorRejectAllowed = (interviewSummary.Status == InterviewStatus.Completed ||
                                                                interviewSummary.Status == InterviewStatus.RejectedByHeadquarters) &&
                                                               authorizedUser.IsSupervisor;
                approveRejectAllowed.HqOrAdminApproveAllowed = (interviewSummary.Status == InterviewStatus.Completed ||
                                                                interviewSummary.Status == InterviewStatus.ApprovedBySupervisor ||
                                                                interviewSummary.Status == InterviewStatus.RejectedBySupervisor /*&& interviewSummary.ReceivedByInterviewerAtUtc == null*/) &&
                                                               (authorizedUser.IsHeadquarter || authorizedUser.IsAdministrator);
                approveRejectAllowed.SupervisorApproveAllowed = (interviewSummary.Status == InterviewStatus.Completed ||
                                                                 interviewSummary.Status == InterviewStatus.RejectedByHeadquarters ||
                                                                 interviewSummary.Status == InterviewStatus.RejectedBySupervisor /*&& interviewSummary.ReceivedByInterviewerAtUtc == null*/)
                                                                &&  authorizedUser.IsSupervisor;

                approveRejectAllowed.ReceivedByInterviewer = interviewSummary.ReceivedByInterviewerAtUtc != null;
            }

            approveRejectAllowed.InterviewerShouldbeSelected = approveRejectAllowed.SupervisorRejectAllowed
                                                               && !interviewSummary.IsAssignedToInterviewer; 

            return approveRejectAllowed;
        }

        public ActionResult InterviewHistory(Guid id)
        {
            return this.View(interviewHistoryViewFactory.Load(id, reduced: false));
        }

        [ExtraHeaderPermissions(HeaderPermissionType.Esri)]
        public ActionResult InterviewAreaFrame(Guid id, string questionId)
        {
            InterviewSummary interviewSummary = this.interviewSummaryViewFactory.Load(id);

            if (interviewSummary == null)
                return NotFound();

            bool isAccessAllowed = CurrentUserCanAccessInterview(interviewSummary);
            if (!isAccessAllowed)
                return NotFound();

            var identity = Identity.Parse(questionId);
            var interview = this.statefulInterviewRepository.GetOrThrow(id.FormatGuid());
            var area = interview.GetAreaQuestion(identity)?.GetAnswer()?.Value;

            var questionnaire = this.questionnaireRepository.GetQuestionnaireOrThrow(interview.QuestionnaireIdentity, interview.Language);
            var geometryType = questionnaire.GetQuestionGeometryType(identity.Id);

            var neighboringIds = questionnaire.IsNeighboringSupport(identity.Id)
                ? interview.GetNeighboringQuestionIdentities(identity)
                : Enumerable.Empty<Identity>();
            var neighbors = neighboringIds
                .Select(qId =>
                {
                    var question = interview.GetQuestion(qId);
                    var parentRosterInstance = question.Parent;
                    var areaQuestion = question.GetAsInterviewTreeAreaQuestion();

                    return new GeographyNeighbor
                    {
                        Title = parentRosterInstance.Title.Text,
                        Geometry = areaQuestion?.GetAnswer()?.Value?.Geometry
                    };
                })
                .Where(neighbor => neighbor.Geometry != null)
                .ToArray();

            return this.View(new GeographyPreview()
            {
                AreaAnswer = area, 
                Geometry = geometryType ?? GeometryType.Polygon,
                Neighbors = neighbors,
            });
        }
    }

    public class GeographyPreview
    {
        public Area AreaAnswer { set; get; }
        public GeographyNeighbor[] Neighbors  { set; get; }
        public GeometryType Geometry { set; get; }
    }

    public class GeographyNeighbor
    {
        public string Title { get; set; }
        public string Geometry { get; set; }
    }


    public class InterviewReviewModel
    {
        public InterviewReviewModel(ApproveRejectAllowed approveRejectAllowed)
        {
            this.ApproveReject = approveRejectAllowed;
        }

        public string Id { get; set; }
        
        public string CoverPageId { get; set; }

        public string Key { get; set; }

        public DateTime LastUpdatedAtUtc { get; set; }

        public ApproveRejectAllowed ApproveReject { get; }

        public string StatusName { get; set; }

        public string Responsible { get; set; }

        public string ResponsibleRole { get; set; }

        public string InterviewsUrl { get; set; }

        public string ResponsibleProfileUrl { get; set; }
        public string Supervisor { get; set; }
        public int? AssignmentId { get; set; }
        public string QuestionnaireTitle { get; set; }
        public long QuestionnaireVersion { get; set; }
        public string InterviewDuration { get; set; }
        public string PdfUrl { get; set; }

        public CalendarEventView CalendarEvent { get; set; }
        public InterviewMode InterviewMode { get; set; }
        public string WebInterviewUrl { get; set; }
        public string AssignmentDetailsUrl { get; set; }
        public bool CanBeReassigned { get; set; }
        public bool IsSupervisor { get; set; }
        public bool CanBeUnapprovedByHQ { get; set; }
        public bool CanBeDeleted { get; set; }
        public bool IsObserving { get; set; }
        public bool CanChangeToCapi { get; set; }
        public bool CanChangeToCawi { get; set; }
        public DateTime? ReceivedByInterviewerAtUtc { get; set; }
        public string CommandsUrl { get; set; }
        public object Api { get; set; }
    }

    public class CalendarEventView
    {
        public  DateTime StartUtc { set; get; }
        public string StartTimezone { set; get; } = String.Empty;
        public string Comment { get; set; } = String.Empty;
    }
}
