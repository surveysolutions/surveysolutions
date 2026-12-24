using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using NUnit.Framework;
using WB.Core.BoundedContexts.Designer.AnonymousQuestionnaires;
using WB.Core.BoundedContexts.Designer.Commands.Questionnaire;
using WB.Core.BoundedContexts.Designer.DataAccess;
using WB.Core.BoundedContexts.Designer.Implementation.Services.QuestionnairePostProcessors;
using WB.Core.BoundedContexts.Designer.MembershipProvider;
using WB.Core.BoundedContexts.Designer.MembershipProvider.Roles;
using WB.Core.BoundedContexts.Designer.Views.Questionnaire.Edit;
using WB.Core.Infrastructure.CommandBus;
using WB.UI.Designer.Controllers;
using WB.UI.Designer.Filters;

namespace WB.Tests.Unit.Designer.Applications.QuestionnaireControllerTests
{
    [TestFixture]
    [TestOf(typeof(QuestionnaireController))]
    internal class when_managing_anonymous_sharing : QuestionnaireControllerTestContext
    {
        private static readonly Guid QuestionnaireId = Guid.Parse("11111111111111111111111111111111");
        private static readonly Guid UserId = Guid.Parse("22222222222222222222222222222222");

        [TestCase(null, true)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public async Task when_changing_sharing_should_save_only_the_requested_state(bool? initialState, bool isActive)
        {
            using var dbContext = Create.InMemoryDbContext();
            if (initialState.HasValue)
                AddRecord(dbContext, initialState.Value);

            var postProcessor = new AnonymousSharingPostProcessor(dbContext);
            var questionnaire = Create.Questionnaire(UserId,
                Create.QuestionnaireDocument(QuestionnaireId, title: "Test questionnaire"));
            var commandService = new Mock<ICommandService>();
            commandService.Setup(x => x.Execute(It.IsAny<ICommand>(), It.IsAny<string>()))
                .Callback<ICommand, string>((command, _) =>
                {
                    if (command is EnableAnonymousSharing enable)
                        postProcessor.Process(questionnaire, enable);
                    else if (command is DisableAnonymousSharing disable)
                        postProcessor.Process(questionnaire, disable);
                });
            var postCommitActions = new Mock<IPostCommitActions>();
            var controller = CreateController(commandService.Object, dbContext, postCommitActions: postCommitActions.Object);

            var result = await controller.UpdateAnonymousQuestionnaireSettings(QuestionnaireId,
                new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = isActive });

            var json = result.Should().BeOfType<JsonResult>().Subject;
            dbContext.ChangeTracker.Clear();
            var saved = await dbContext.AnonymousQuestionnaires.SingleAsync(a => a.QuestionnaireId == QuestionnaireId);
            saved.IsActive.Should().Be(isActive);
            json.Value.Should().BeEquivalentTo(new
            {
                saved.AnonymousQuestionnaireId,
                IsActive = isActive,
                saved.GeneratedAtUtc
            });
            commandService.Verify(x => x.Execute(It.IsAny<EnableAnonymousSharing>(), It.IsAny<string>()),
                isActive ? Times.Once : Times.Never);
            commandService.Verify(x => x.Execute(It.IsAny<DisableAnonymousSharing>(), It.IsAny<string>()),
                isActive ? Times.Never : Times.Once);
            postCommitActions.Verify(x => x.Enqueue(It.IsAny<Func<Task>>()), isActive ? Times.Once : Times.Never);
        }

        [Test]
        public async Task when_enabling_not_shared_questionnaire_should_execute_enable_command()
        {
            var commandService = new Mock<ICommandService>();
            var postCommitActions = new Mock<IPostCommitActions>();
            var dbContext = Create.InMemoryDbContext();
            commandService
                .Setup(x => x.Execute(It.IsAny<ICommand>(), It.IsAny<string>()))
                .Callback<ICommand, string>((_, _) => AddRecord(dbContext, isActive: true));
            var controller = CreateController(commandService.Object, dbContext, postCommitActions: postCommitActions.Object);

            var result = await controller.UpdateAnonymousQuestionnaireSettings(QuestionnaireId,
                new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = true });

            result.Should().BeOfType<JsonResult>();
            commandService.Verify(x => x.Execute(
                It.Is<ICommand>(c => c is EnableAnonymousSharing
                                     && ((EnableAnonymousSharing) c).QuestionnaireId == QuestionnaireId
                                     && ((EnableAnonymousSharing) c).ResponsibleId == UserId
                                     && !((EnableAnonymousSharing) c).IsResponsibleAdmin),
                It.IsAny<string>()), Times.Once);
            postCommitActions.Verify(x => x.Enqueue(It.IsAny<Func<Task>>()), Times.Once);
        }

        [Test]
        public async Task when_enabling_already_enabled_questionnaire_should_execute_command_for_locked_state_check()
        {
            var commandService = new Mock<ICommandService>();
            var dbContext = Create.InMemoryDbContext();
            AddRecord(dbContext, isActive: true);
            var controller = CreateController(commandService.Object, dbContext);

            await controller.UpdateAnonymousQuestionnaireSettings(QuestionnaireId,
                new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = true });

            commandService.Verify(x => x.Execute(
                It.Is<EnableAnonymousSharing>(c => c.QuestionnaireId == QuestionnaireId),
                It.IsAny<string>()), Times.Once);
        }

        [Test]
        public async Task when_disabling_enabled_questionnaire_should_execute_disable_command()
        {
            var commandService = new Mock<ICommandService>();
            var dbContext = Create.InMemoryDbContext();
            AddRecord(dbContext, isActive: true);
            var controller = CreateController(commandService.Object, dbContext);

            await controller.UpdateAnonymousQuestionnaireSettings(QuestionnaireId,
                new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = false });

            commandService.Verify(x => x.Execute(
                It.Is<ICommand>(c => c is DisableAnonymousSharing && ((DisableAnonymousSharing) c).QuestionnaireId == QuestionnaireId),
                It.IsAny<string>()), Times.Once);
        }

        [Test]
        public async Task when_disabling_never_shared_questionnaire_should_return_disabled_settings()
        {
            var commandService = new Mock<ICommandService>();
            var postCommitActions = new Mock<IPostCommitActions>();
            var dbContext = Create.InMemoryDbContext();
            var controller = CreateController(
                commandService.Object,
                dbContext,
                postCommitActions: postCommitActions.Object);

            var result = await controller.UpdateAnonymousQuestionnaireSettings(
                QuestionnaireId,
                new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = false });

            var jsonResult = result.Should().BeOfType<JsonResult>().Subject;
            jsonResult.Value.Should().BeEquivalentTo(new
            {
                AnonymousQuestionnaireId = (Guid?)null,
                IsActive = false,
                GeneratedAtUtc = (DateTime?)null
            });
            commandService.Verify(x => x.Execute(
                It.Is<DisableAnonymousSharing>(c => c.QuestionnaireId == QuestionnaireId),
                It.IsAny<string>()), Times.Once);
            postCommitActions.Verify(x => x.Enqueue(It.IsAny<Func<Task>>()), Times.Never);
        }

        [Test]
        public async Task when_regenerating_link_should_execute_regenerate_command_with_admin_flag()
        {
            var commandService = new Mock<ICommandService>();
            var postCommitActions = new Mock<IPostCommitActions>();
            var dbContext = Create.InMemoryDbContext();
            AddRecord(dbContext, isActive: true);
            var controller = CreateController(commandService.Object, dbContext,
                isAdmin: true, postCommitActions: postCommitActions.Object);

            var result = await controller.RegenerateAnonymousQuestionnaireLink(QuestionnaireId);

            result.Should().BeOfType<JsonResult>();
            commandService.Verify(x => x.Execute(
                It.Is<ICommand>(c => c is RegenerateAnonymousSharingLink
                                     && ((RegenerateAnonymousSharingLink) c).QuestionnaireId == QuestionnaireId
                                     && ((RegenerateAnonymousSharingLink) c).IsResponsibleAdmin),
                It.IsAny<string>()), Times.Once);
            postCommitActions.Verify(x => x.Enqueue(It.IsAny<Func<Task>>()), Times.Once);
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public async Task when_administrator_has_no_edit_access_should_forbid_sharing_commands(bool regenerate, bool isActive)
        {
            var commandService = new Mock<ICommandService>();
            var controller = CreateController(commandService.Object, Create.InMemoryDbContext(),
                isAdmin: true, hasEditAccess: false);

            var result = regenerate
                ? await controller.RegenerateAnonymousQuestionnaireLink(QuestionnaireId)
                : await controller.UpdateAnonymousQuestionnaireSettings(QuestionnaireId,
                    new QuestionnaireController.UpdateAnonymousQuestionnaireSettingsModel { IsActive = isActive });

            result.Should().BeOfType<ForbidResult>();
            commandService.Verify(x => x.Execute(It.IsAny<ICommand>(), It.IsAny<string>()), Times.Never);
        }

        private static void AddRecord(DesignerDbContext dbContext, bool isActive)
        {
            dbContext.AnonymousQuestionnaires.Add(new AnonymousQuestionnaire
            {
                QuestionnaireId = QuestionnaireId,
                AnonymousQuestionnaireId = Guid.NewGuid(),
                IsActive = isActive,
                GeneratedAtUtc = DateTime.UtcNow
            });
            dbContext.SaveChanges();
        }

        private static QuestionnaireController CreateController(ICommandService commandService, DesignerDbContext dbContext,
            bool isAdmin = false, IPostCommitActions postCommitActions = null, bool hasEditAccess = true)
        {
            var users = new Mock<UserManager<DesignerIdentityUser>>(
                Mock.Of<IUserStore<DesignerIdentityUser>>(), null, null, null, null, null, null, null, null);
            users.Setup(x => x.GetUserAsync(It.IsAny<ClaimsPrincipal>()))
                .ReturnsAsync((DesignerIdentityUser) null);

            var viewFactory = new Mock<IQuestionnaireViewFactory>();
            viewFactory.Setup(x => x.Load(It.IsAny<QuestionnaireViewInputModel>())).Returns(Create.QuestionnaireView());
            viewFactory.Setup(x => x.HasUserChangeAccessToQuestionnaire(QuestionnaireId, UserId)).Returns(hasEditAccess);
            var controller = CreateQuestionnaireController(
                commandService: commandService,
                questionnaireViewFactory: viewFactory.Object,
                dbContext: dbContext,
                postCommitActions: postCommitActions,
                userManager: users.Object);

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, UserId.ToString()),
                new Claim(ClaimTypes.Name, "user"),
            }.ToList();
            if (isAdmin)
                claims.Add(new Claim(ClaimTypes.Role, SimpleRoleEnum.Administrator.ToString()));

            controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
            return controller;
        }
    }
}
