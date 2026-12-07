using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using WB.Services.Export.CsvExport;
using WB.Services.Export.ExportProcessHandlers;
using WB.Services.Export.ExportProcessHandlers.Implementation.Handlers;
using WB.Services.Export.Infrastructure;
using WB.Services.Export.Models;
using WB.Services.Export.Questionnaire;
using WB.Services.Export.Services.Processing;
using WB.Services.Infrastructure.Tenant;

namespace WB.Services.Export.Tests.ExportProcessHandlersTests
{
    [TestOf(typeof(TabularFormatDataExportHandler))]
    public class TabularFormatDataExportHandlerTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public async Task should_rename_order_file_only_when_it_exists(bool exists)
        {
            var fileSystem = new Mock<IFileSystemAccessor>();
            var tabPath = Path.Combine("base", "rnd__order.tab");
            fileSystem.Setup(x => x.IsFileExists(tabPath)).Returns(exists);
            var handler = new TabularFormatDataExportHandler(Mock.Of<ITabularFormatExportService>(),
                Mock.Of<IEnvironmentContentService>(), Mock.Of<IQuestionnaireExportStructureFactory>(), fileSystem.Object);
            var state = new ExportState(new DataExportProcessArgs(new ExportSettings(
                DataExportFormat.Tabular, new QuestionnaireId(Guid.Empty.ToString()), new TenantInfo("http://test", ""))))
            {
                ExportTempFolder = "base"
            };

            await handler.ExportDataAsync(state, CancellationToken.None);

            fileSystem.Verify(x => x.MoveFile(tabPath, Path.Combine("base", "rnd__order.txt")),
                exists ? Times.Once() : Times.Never());
        }
    }
}
