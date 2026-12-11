using System;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using SkiaSharp;
using SkiaSharp.QrCode.Image;
using Vite.Extensions.AspNetCore;
using WB.Core.BoundedContexts.Designer;
using WB.Core.BoundedContexts.Designer.Aggregates;
using WB.Core.BoundedContexts.Designer.AnonymousQuestionnaires;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire;
using WB.Core.BoundedContexts.Designer.DataAccess;
using WB.Core.BoundedContexts.Designer.MembershipProvider;
using WB.Core.BoundedContexts.Designer.Scenarios;
using WB.Core.BoundedContexts.Designer.Services;
using WB.Core.BoundedContexts.Designer.Verifier;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.ChangeHistory;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.Edit;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.Edit.QuestionnaireInfo;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.Infrastructure.CommandBus;
using WB.Core.Infrastructure.FileSystem;
using WB.UI.Designer.Code;
using WB.UI.Designer.Controllers.Api.Designer;
using WB.UI.Designer.Extensions;
using WB.UI.Designer.Filters;
using WB.UI.Designer.Models;
using WB.UI.Designer.Resources;
using WB.UI.Shared.Web.Attributes;
using WB.UI.Shared.Web.Services;

namespace WB.UI.Designer.Controllers
{
    [AuthorizeOrAnonymousQuestionnaire]
    [ResponseCache(NoStore = true)]
    [QuestionnairePermissions]
    public partial class QuestionnaireController : QControllerBase
    {
        private const int AnonymousSharingEmailTimeoutSeconds = 30;
        public class QuestionnaireCloneModel
        {
            [Key]
            public Guid QuestionnaireId { get; set; }

            public Guid? Revision { get; set; }

            [Required(ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessageResourceName = nameof(ErrorMessages.QuestionnaireTitle_required))]
            [StringLength(AbstractVerifier.MaxTitleLength, ErrorMessageResourceName = nameof(ErrorMessages.QuestionnaireTitle_MaxLength), ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessage = null)]
            public string? Title { get; set; }

            public bool IsDeleted { get; set; }

            public bool IncludeScenarios { get; set; } = true;
        }

        public class QuestionnaireViewModel
        {
            [Required(ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessageResourceName = "QuestionnaireTitle_required")]
            [StringLength(AbstractVerifier.MaxTitleLength, ErrorMessageResourceName = nameof(ErrorMessages.QuestionnaireTitle_MaxLength), ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessage = null)]
            public string? Title { get; set; }

            [Required(ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessageResourceName = "QuestionnaireVariable_required")]
            [RegularExpression(AbstractVerifier.VariableRegularExpression, ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessageResourceName = nameof(ErrorMessages.QuestionnaireVariable_rules))]
            [StringLength(AbstractVerifier.DefaultVariableLengthLimit, ErrorMessageResourceName = nameof(ErrorMessages.QuestionnaireVariable_MaxLength), ErrorMessageResourceType = typeof(ErrorMessages), ErrorMessage = null)]
            public string? Variable { get; set; }

            public bool IsPublic { get; set; }
        }

        private class ComboItem
        {
            public string? Name { get; set; }
            public Guid? Value { get; set; }
        }

        private readonly ICommandService commandService;
        private readonly IQuestionnaireChangeHistoryFactory questionnaireChangeHistoryFactory;
        private readonly IFileSystemAccessor fileSystemAccessor;
        private readonly ILookupTableService lookupTableService;
        private readonly IQuestionnaireInfoFactory questionnaireInfoFactory;
        private readonly ILogger<QuestionnaireController> logger;
        private readonly IQuestionnaireInfoViewFactory questionnaireInfoViewFactory;
        private readonly ICategoricalOptionsImportService categoricalOptionsImportService;
        private readonly IReusableCategoriesService reusableCategoriesService;
        private readonly IEmailSender emailSender;
        private readonly IViewRenderService viewRenderService;
        private readonly UserManager<DesignerIdentityUser> users;
        private readonly IQuestionnaireHistoryVersionsService questionnaireHistoryVersionsService;
        private readonly ITagHelperComponentManager tagHelperComponentManager;
        private readonly IWebHostEnvironment webHost;
        private readonly IOptions<ViteTagOptions> options;
        private readonly IMemoryCache memoryCache;
        private readonly ITransactionRollbackState transactionRollbackState;
        private readonly IPostCommitActions postCommitActions;

        public QuestionnaireController(
            IQuestionnaireViewFactory questionnaireViewFactory,
            IFileSystemAccessor fileSystemAccessor,
            ILogger<QuestionnaireController> logger,
            IQuestionnaireInfoFactory questionnaireInfoFactory,
            IQuestionnaireChangeHistoryFactory questionnaireChangeHistoryFactory,
            IQuestionnaireHistoryVersionsService questionnaireHistoryVersionsService,
            ILookupTableService lookupTableService,
            IQuestionnaireInfoViewFactory questionnaireInfoViewFactory,
            ICategoricalOptionsImportService categoricalOptionsImportService,
            ICommandService commandService,
            DesignerDbContext dbContext,
            IReusableCategoriesService reusableCategoriesService,
            IEmailSender emailSender,
            IViewRenderService viewRenderService,
            UserManager<DesignerIdentityUser> users,
            ITagHelperComponentManager tagHelperComponentManager,
            IWebHostEnvironment webHost,
            IOptions<ViteTagOptions> options,
            IMemoryCache memoryCache,
            ITransactionRollbackState transactionRollbackState,
            IPostCommitActions postCommitActions)
            : base(dbContext, questionnaireViewFactory)
        {
            this.fileSystemAccessor = fileSystemAccessor;
            this.logger = logger;
            this.questionnaireInfoFactory = questionnaireInfoFactory;
            this.questionnaireChangeHistoryFactory = questionnaireChangeHistoryFactory;
            this.lookupTableService = lookupTableService;
            this.questionnaireInfoViewFactory = questionnaireInfoViewFactory;
            this.categoricalOptionsImportService = categoricalOptionsImportService;
            this.commandService = commandService;
            this.reusableCategoriesService = reusableCategoriesService;
            this.emailSender = emailSender;
            this.viewRenderService = viewRenderService;
            this.users = users;
            this.questionnaireHistoryVersionsService = questionnaireHistoryVersionsService;
            this.tagHelperComponentManager = tagHelperComponentManager;
            this.webHost = webHost;
            this.options = options;
            this.memoryCache = memoryCache;
            this.transactionRollbackState = transactionRollbackState;
            this.postCommitActions = postCommitActions;
        }

        [Route("questionnaire/details/{id}/nosection/{entityType}/{entityId}")]
        public IActionResult DetailsNoSection(QuestionnaireRevision id,
            Guid? chapterId, string entityType, Guid? entityid)
        {
            if (User.IsAdmin() || this.UserHasAccessToEditOrViewQuestionnaire(id))
            {
                // get section id and redirect
                var sectionId = questionnaireInfoFactory.GetSectionIdForItem(id, entityid);
                return RedirectToActionPermanent("Index", "Q", new RouteValueDictionary
                {
                    { "id", id.ToString() }, {"chapterId", sectionId.FormatGuid()},{ "entityType", entityType},{ "entityid", entityid.FormatGuid()}
                });
            }

            return this.LackOfPermits();
        }

        [AntiForgeryFilter]
        [Route("questionnaire/details/{id}")]
        [Route("questionnaire/details/{id}/chapter/{chapterId}/{entityType}/{entityId}")]
        public IActionResult Details(QuestionnaireRevision? id, Guid? chapterId, string entityType, Guid? entityid)
        {
            if(id == null)
                return this.RedirectToAction("Index", "QuestionnaireList");

            var questionnaire = questionnaireViewFactory.Load(id);
            if (questionnaire == null || questionnaire.Source.IsDeleted)
                return NotFound();

            if (ShouldRedirectToOriginalId(id))
            {
                //return Redirect($"/q/details/{sid}");
                return RedirectToAction("Index", "Q", new RouteValueDictionary
                {
                    { "id", id.OriginalQuestionnaireId.FormatGuid() }, { "chapterId", chapterId?.FormatGuid() }, { "entityType", entityType }, { "entityid", entityid?.FormatGuid() }
                });
            }

            if (User.IsAdmin() || this.UserHasAccessToEditOrViewQuestionnaire(id))
            {
                var newId = id.QuestionnaireId.FormatGuid() + (id.Version.HasValue ? $"${id.Version.Value}" : "");
                return RedirectPermanent($"/q/details/{newId}");
            }
            
            return LackOfPermits();
        }

        [Authorize]
        public IActionResult Clone(QuestionnaireRevision id)
        {
            var questionnaireId = id.OriginalQuestionnaireId ?? id.QuestionnaireId;
            QuestionnaireView? questionnaire = this.questionnaireViewFactory.Load(id);
            if (questionnaire == null) return NotFound();
            
            QuestionnaireView model = questionnaire;
            return View(
                    new QuestionnaireCloneModel
                    {
                        Title = $"Copy of {model.Title}",
                        QuestionnaireId = questionnaireId,
                        Revision = id.Revision,
                        IsDeleted = model.Source.IsDeleted
                    });
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Clone(QuestionnaireCloneModel model)
        {
            if (this.ModelState.IsValid)
            {
                QuestionnaireView? questionnaire =
                    this.questionnaireViewFactory.Load(new QuestionnaireRevision(model.QuestionnaireId, model.Revision));

                if (questionnaire == null)
                    return NotFound();

                QuestionnaireView sourceModel = questionnaire;
                try
                {
                    var questionnaireId = Guid.NewGuid();

                    var command = new CloneQuestionnaire(questionnaireId, model.Title ?? "", User.GetId(),
                        false, sourceModel.Source);

                    this.commandService.Execute(command);

                    if (model.IncludeScenarios)
                    {
                        var sourceScenarios = await dbContext.Scenarios
                            .AsNoTracking()
                            .Where(s => s.QuestionnaireId == model.QuestionnaireId)
                            .Select(s => new StoredScenario
                            {
                                QuestionnaireId = questionnaireId,
                                Title = s.Title,
                                Steps = s.Steps
                            })
                            .ToListAsync();

                        dbContext.Scenarios.AddRange(sourceScenarios);
                    }

                    await dbContext.SaveChangesAsync();

                    return this.RedirectToAction("Details", "Q", new { id = questionnaireId.FormatGuid() });
                }
                catch (Exception e)
                {
                    logger.LogError(e, $"Error on questionnaire cloning.Source questionnaire: {model.QuestionnaireId}${model.Revision}");

                    var domainException = e.GetSelfOrInnerAs<QuestionnaireException>();
                    if (domainException != null)
                    {
                        // The failed command may have staged partial writes; the handler returns a view, so mark the transaction.
                        this.transactionRollbackState.MarkRollbackOnly();
                        this.Error(domainException.Message);
                        logger.LogError(domainException, "Questionnaire controller -> clone: " + domainException.Message);
                    }
                    else
                    {
                        throw;
                    }
                }
            }

            return this.View(model);
        }

        [Authorize]
        public IActionResult Create()
        {
            return this.View(new QuestionnaireViewModel());
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Create(QuestionnaireViewModel model)
        {
            if (this.ModelState.IsValid)
            {
                var questionnaireId = Guid.NewGuid();

                try
                {
                    var command = new CreateQuestionnaire(
                        questionnaireId: questionnaireId,
                        text: model.Title ?? "",
                        responsibleId: User.GetId(),
                        isPublic: model.IsPublic,
                        variable: model.Variable ?? "");

                    this.commandService.Execute(command);
                    this.dbContext.SaveChanges();

                    return this.RedirectToAction("Details", "Q", new { id = questionnaireId.FormatGuid() });
                }
                catch (QuestionnaireException e)
                {
                    // The failed command may have staged partial writes; the handler returns a view, so mark the transaction.
                    this.transactionRollbackState.MarkRollbackOnly();
                    this.Error(e.Message);
                    logger.LogError(e, "Error on questionnaire creation.");
                }
            }

            return View(model);
        }

        [Authorize]
        [HttpPost]
        [ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(Guid id)
        {
            QuestionnaireView? model = this.GetQuestionnaireView(id);
            if (model != null)
            {
                if ((model.CreatedBy != User.GetId()) && !User.IsAdmin())
                {
                    this.Error(Resources.QuestionnaireController.ForbiddenDelete);
                }
                else
                {
                    var command = new DeleteQuestionnaire(model.PublicKey, User.GetId());
                    this.commandService.Execute(command);

                    this.Success(string.Format(Resources.QuestionnaireController.SuccessDeleteMessage, model.Title));
                }
            }
            return this.RedirectToAction("Index", "QuestionnaireList");
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Revert(Guid id, Guid commandId)
        {
            var historyReferenceId = commandId;

            bool hasAccess = this.User.IsAdmin() || this.questionnaireViewFactory.HasUserChangeAccessToQuestionnaire(id, this.User.GetId());
            if (!hasAccess)
            {
                this.Error(Resources.QuestionnaireController.ForbiddenRevert);
                return this.RedirectToAction("Index", "QuestionnaireList");
            }

            var command = new RevertVersionQuestionnaire(id, historyReferenceId, this.User.GetId());
            this.commandService.Execute(command);

            string sid = id.FormatGuid();
            return Redirect($"/q/details/{sid}");
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<ActionResult<bool>> SaveComment(Guid id, Guid historyItemId, string comment)
        {
            bool hasAccess = this.User.IsAdmin() 
                || this.questionnaireViewFactory.HasUserChangeAccessToQuestionnaire(id, this.User.GetId());

            if (!hasAccess)
                return false;

            var canEdit = this.questionnaireViewFactory.HasUserAccessToEditComments(historyItemId, this.User.GetId());

            if (!canEdit) return false;

            return await this.questionnaireHistoryVersionsService.UpdateRevisionCommentaryAsync(
                historyItemId.FormatGuid(), comment);
        }

        [Authorize]
        [AntiForgeryFilter]
        public async Task<IActionResult> QuestionnaireHistory(QuestionnaireRevision id, int? p, string? search,
            bool searchIdsOnly = false, bool searchWholeWord = false)
        {
            bool hasAccess = this.User.IsAdmin() || this.questionnaireViewFactory.HasUserAccessToQuestionnaire(id, this.User.GetIdOrNull());
            if (!hasAccess)
            {
                this.Error(ErrorMessages.NoAccessToQuestionnaire);
                return this.RedirectToAction("Index", "QuestionnaireList");
            }
            var questionnaireInfoView = this.questionnaireInfoViewFactory.Load(id, this.User.GetIdOrNull());
            if (questionnaireInfoView == null) return NotFound();

            QuestionnaireChangeHistory? questionnairePublicListViewModels = 
                await questionnaireChangeHistoryFactory.LoadAsync(id.QuestionnaireId, p ?? 1, GlobalHelper.GridPageItemsCount,
                    this.User, search, searchIdsOnly, searchWholeWord);
            if (questionnairePublicListViewModels == null)
                return NotFound();

            questionnairePublicListViewModels.ReadonlyMode = questionnaireInfoView.IsReadOnlyForUser;

            return this.View(questionnairePublicListViewModels);
        }

        [Authorize]
        public IActionResult ExpressionGeneration(Guid? id)
        {
            ViewBag.QuestionnaireId = id ?? Guid.Empty;
            return this.View();
        }

        private QuestionnaireView? GetQuestionnaireView(Guid id)
        {
            QuestionnaireView? questionnaire = this.questionnaireViewFactory.Load(new QuestionnaireViewInputModel(id));
            return questionnaire;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult GetLanguages(QuestionnaireRevision id)
        {
            QuestionnaireView? questionnaire = this.questionnaireViewFactory.Load(id);
            if (questionnaire == null) return NotFound();

            var comboBoxItems =
                new ComboItem
                {
                    Name = !string.IsNullOrEmpty(questionnaire.Source.DefaultLanguageName) ?
                        questionnaire.Source.DefaultLanguageName :
                        QuestionnaireHistoryResources.Translation_Original,
                    Value = null
                }.ToEnumerable()
                .Concat(
                    questionnaire.Source.Translations.Select(
                        i => new ComboItem { Name = i.Name ?? Resources.QuestionnaireController.Untitled, Value = i.Id })
                );
            return this.Json(comboBoxItems);
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult AssignFolder(Guid id, Guid folderId)
        {
            QuestionnaireView? questionnaire = GetQuestionnaireView(id);
            if (questionnaire == null)
                return NotFound();

            string referer = Request.Headers["Referer"].ToString();
            if (!string.IsNullOrEmpty(referer) && Url.IsLocalUrl(referer))
            {
                return this.Redirect(referer);
            }
            
            return Redirect(Url.Content("~/"));
        }

        /*[HttpGet]
        [Authorize(Roles = "Administrator")]
        public FileResult? Backup(Guid id)
        {
            var stream = this.questionnaireBackupService.GetBackupQuestionnaire(id, out string questionnaireFileName);
            
            return stream == null
                    ? null
                    : File(stream, "application/zip", $"{questionnaireFileName}.zip");
            
        }*/

        public class UpdateAnonymousQuestionnaireSettingsModel
        {
            public bool IsActive { get; set; }
        }
        
        [Authorize]
        [HttpPost]
        [QuestionnairePermissions(true)]
        [Route("questionnaire/updateAnonymousQuestionnaireSettings/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateAnonymousQuestionnaireSettings(Guid id, [FromBody] UpdateAnonymousQuestionnaireSettingsModel postModel)
        {
            if (GetQuestionnaireView(id) == null)

                return NotFound();


            if (!this.questionnaireViewFactory.HasUserChangeAccessToQuestionnaire(id, User.GetId()))
                return Forbid();

            bool isActive = postModel.IsActive;
            if (isActive)
                this.commandService.Execute(new EnableAnonymousSharing(id, User.GetId(), User.IsAdmin()));
            else
                this.commandService.Execute(new DisableAnonymousSharing(id, User.GetId(), User.IsAdmin()));

            await dbContext.SaveChangesAsync();

            var anonymousQuestionnaire = await this.GetAnonymousQuestionnaireAsync(id);

            if (anonymousQuestionnaire == null)
            {
                if (isActive)
                    return NotFound();

                return Json(new
                {
                    AnonymousQuestionnaireId = (Guid?)null,
                    IsActive = false,
                    GeneratedAtUtc = (DateTime?)null,
                });
            }

            if (isActive)
                this.postCommitActions.Enqueue(
                    () => TrySendAnonymousSharingEmailAsync(id, anonymousQuestionnaire.AnonymousQuestionnaireId, questionnaireView: null));
            
            return Json(new
            {
                AnonymousQuestionnaireId = anonymousQuestionnaire.AnonymousQuestionnaireId,
                IsActive = isActive,
                GeneratedAtUtc = anonymousQuestionnaire.GeneratedAtUtc,
            });
        }

        [Authorize]
        [HttpPost]
        [QuestionnairePermissions(true)]
        [Route("questionnaire/regenerateAnonymousQuestionnaireLink/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RegenerateAnonymousQuestionnaireLink(Guid id)
        {
            if (GetQuestionnaireView(id) == null)
                return NotFound();

            if (!this.questionnaireViewFactory.HasUserChangeAccessToQuestionnaire(id, User.GetId()))
                return Forbid();

            this.commandService.Execute(new RegenerateAnonymousSharingLink(id, User.GetId(), User.IsAdmin()));

            var anonymousQuestionnaire = await this.GetAnonymousQuestionnaireAsync(id);
            if (anonymousQuestionnaire == null)
                return NotFound();

            this.postCommitActions.Enqueue(
                () => TrySendAnonymousSharingEmailAsync(id, anonymousQuestionnaire.AnonymousQuestionnaireId, questionnaireView: null));
            
            return Json(new
            {
                AnonymousQuestionnaireId = anonymousQuestionnaire.AnonymousQuestionnaireId, 
                IsActive = true,
                GeneratedAtUtc = anonymousQuestionnaire.GeneratedAtUtc,
            });
        }

        private Task<AnonymousQuestionnaire?> GetAnonymousQuestionnaireAsync(Guid questionnaireId)
            => dbContext.AnonymousQuestionnaires
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.QuestionnaireId == questionnaireId);

        private async Task TrySendAnonymousSharingEmailAsync(Guid id, Guid anonymousQuestionnaireId, QuestionnaireView? questionnaireView)
        {
            var requestAborted = CancellationToken.None;
            try
            {
                requestAborted = HttpContext.RequestAborted;
                // Resolve all request-scoped data eagerly before launching the email task.
                // This ensures the background task does not access HttpContext or request-scoped
                // services after the action returns (e.g. on timeout).
                var user = await this.users.GetUserAsync(User);
                if (user?.Email == null)
                    return;

                questionnaireView ??= GetQuestionnaireView(id);
                if (questionnaireView == null)
                {
                    logger.LogWarning("Anonymous sharing email skipped: questionnaire {QuestionnaireId} not found", id);
                    return;
                }

                var questionnaireTitle = questionnaireView.Title;
                var sharingLink = Url.Action("Details", "Q", new { id = anonymousQuestionnaireId }, Request.Scheme);
                if (sharingLink == null)
                {
                    logger.LogWarning("Anonymous sharing email skipped: could not generate sharing link for questionnaire {QuestionnaireId}", id);
                    return;
                }

                // Only Razor rendering and SMTP send are potentially long-running and are launched
                // as a timed task. They do not use request-scoped services: ViewRenderService
                // creates its own DefaultHttpContext, and MailSender uses only singleton options.
                var userName = User.GetUserNameOrNull() ?? user.UserName ?? string.Empty;
                var sendTask = SendEmailAsync(user.Email, userName, sharingLink, questionnaireTitle);
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(AnonymousSharingEmailTimeoutSeconds));

                var completedTask = await Task.WhenAny(
                    sendTask,
                    Task.Delay(Timeout.InfiniteTimeSpan, timeoutCts.Token));

                if (completedTask == sendTask)
                {
                    // Propagate any exception from the send task into the catch blocks below.
                    await sendTask;
                    return;
                }

                if (requestAborted.IsCancellationRequested)
                {
                    // Client disconnected; no need to log, but still observe any eventual fault
                    // so the task does not become an unobserved task exception.
                    _ = sendTask.ContinueWith(
                        t => _ = t.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    return;
                }

                // Timeout: the send task may still be running. Attach a fault-observing
                // continuation so any eventual exception is logged and not left unobserved.
                _ = sendTask.ContinueWith(
                    t => logger.LogError(
                        t.Exception,
                        "Failed to send anonymous sharing notification email for questionnaire {QuestionnaireId} after timeout",
                        id),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                logger.LogWarning("Anonymous sharing email notification timed out for questionnaire {QuestionnaireId}", id);
            }
            catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
            {
                // Client disconnected; no need to log.
            }
            catch (Exception ex)
            {
                // Email notification failure should not break the main operation.
                // SMTP may be misconfigured or unavailable in some environments.
                logger.LogError(ex, "Failed to send anonymous sharing notification email for questionnaire {QuestionnaireId}", id);
            }
        }

        private async Task SendEmailAsync(string userEmail, string userName, string sharingLink, string questionnaireTitle)
        {
            var model = new AnonymousSharingEmailModel(userName, sharingLink, questionnaireTitle);
            var messageBody = await viewRenderService.RenderToStringAsync("Emails/AnonymousSharingEmail", model);
            await emailSender.SendEmailAsync(userEmail,
                NotificationResources.SystemMailer_AnonymousSharingEmail_Subject,
                messageBody);
        }

        [Authorize]
        [HttpGet]
        public IActionResult PublicUrl(Guid id, int height = 250, int width = 250)
        {
            var url = Url.Action("Details", "Q", new{ id = id }, Request.Scheme);
            
            // generate QRCode
            var qrCode = new QrCode(url, new Vector2Slim(height, width), SKEncodedImageFormat.Png);

            // output to file
            using var output = new MemoryStream();
            qrCode.GenerateImage(output);
            return File(output.ToArray(), "image/png", id.FormatGuid() + ".png",
                null, new EntityTagHeaderValue("\"" + id + "\""), false);
        }
    }
}
