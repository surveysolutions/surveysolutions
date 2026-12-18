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
        [Test]
        public async Task should_keep_order_file_with_tab_extension()
        {
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var tabPath = Path.Combine(directory, "rnd__order.tab");
            var tabularExport = new Mock<ITabularFormatExportService>();
            tabularExport.Setup(x => x.ExportInterviewsInTabularFormatAsync(
                    It.IsAny<ExportSettings>(), It.IsAny<string>(), It.IsAny<ExportProgress>(), It.IsAny<CancellationToken>()))
                .Callback(() => File.WriteAllText(tabPath, "header"))
                .Returns(Task.CompletedTask);
            var handler = new TabularFormatDataExportHandler(tabularExport.Object,
                Mock.Of<IEnvironmentContentService>(), Mock.Of<IQuestionnaireExportStructureFactory>());
            var state = new ExportState(new DataExportProcessArgs(new ExportSettings(
                DataExportFormat.Tabular, new QuestionnaireId(Guid.Empty.ToString()), new TenantInfo("http://test", ""))))
            {
                ExportTempFolder = directory
            };

            try
            {
                await handler.ExportDataAsync(state, CancellationToken.None);
                Assert.That(File.Exists(tabPath), Is.True);
                Assert.That(File.Exists(Path.ChangeExtension(tabPath, ".txt")), Is.False);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
