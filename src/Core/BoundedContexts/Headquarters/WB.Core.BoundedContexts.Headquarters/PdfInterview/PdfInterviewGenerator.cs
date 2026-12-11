#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Main.Core.Entities.SubEntities;
using Microsoft.Extensions.Options;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Drawing.BarCodes;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using WB.Core.BoundedContexts.Headquarters.Configs;
using WB.Core.BoundedContexts.Headquarters.PdfInterview.PdfWriters;
using WB.Core.BoundedContexts.Headquarters.Services;
using WB.Core.GenericSubdomains.Portable;
using WB.Core.SharedKernels.DataCollection;
using WB.Core.SharedKernels.DataCollection.Aggregates;
using WB.Core.SharedKernels.DataCollection.Implementation.Aggregates.InterviewEntities;
using WB.Core.SharedKernels.DataCollection.Repositories;
using WB.Infrastructure.Native.Sanitizer;
using PdfInterviewRes = WB.Core.BoundedContexts.Headquarters.Resources.PdfInterview;

namespace WB.Core.BoundedContexts.Headquarters.PdfInterview
{
    public class PdfInterviewGenerator : IPdfInterviewGenerator
    {
        private readonly IQuestionnaireStorage questionnaireStorage;
        private readonly IStatefulInterviewRepository statefulInterviewRepository;
        private readonly IImageFileStorage imageFileStorage;
        private readonly IAttachmentContentService attachmentContentService;
        private readonly IOptions<GoogleMapsConfig> googleMapsConfig;
        private readonly IOptions<HeadquartersConfig> headquartersConfig;
        private readonly IAuthorizedUser authorizedUser;


        public PdfInterviewGenerator(IQuestionnaireStorage questionnaireStorage,
            IStatefulInterviewRepository statefulInterviewRepository,
            IImageFileStorage imageFileStorage,
            IAttachmentContentService attachmentContentService,
            IOptions<GoogleMapsConfig> googleMapsConfig,
            IOptions<HeadquartersConfig> headquartersConfig,
            IAuthorizedUser authorizedUser)
        {
            this.questionnaireStorage = questionnaireStorage;
            this.statefulInterviewRepository = statefulInterviewRepository;
            this.imageFileStorage = imageFileStorage;
            this.attachmentContentService = attachmentContentService;
            this.googleMapsConfig = googleMapsConfig;
            this.headquartersConfig = headquartersConfig;
            this.authorizedUser = authorizedUser;
        }

        static PdfInterviewGenerator()
        {
            IFontResolver pdfInterviewFontResolver = new PdfInterviewFontResolver();
            GlobalFontSettings.FontResolver = pdfInterviewFontResolver;
        }

        public Stream? Generate(Guid interviewId)
        {
            var pdfView = !authorizedUser.IsAuthenticated || authorizedUser.IsInterviewer
                ? PdfView.Interviewer
                : PdfView.Review;
            return Generate(interviewId, pdfView);
        }
        
        public Stream? Generate(Guid interviewId, PdfView pdfView)
        {
            var interview = statefulInterviewRepository.Get(interviewId.FormatGuid());
            if (interview == null)
                return null;

            var questionnaire = questionnaireStorage.GetQuestionnaire(interview.QuestionnaireIdentity, interview.Language);
            if (questionnaire == null)
                return null;

            var nodes = GetAllInterviewNodes(interview, pdfView).ToList();
            var identifyedEntities = questionnaire.GetPrefilledEntities().Select(id => new Identity(id, RosterVector.Empty)).ToList();
            // as on web pages, the layout direction follows the UI language of the transcript
            var isRightToLeft = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
           
            PdfDocument pdfDocument = new PdfDocument();
            Document document = new Document();
            new DefinePdfStyles().Define(document, isRightToLeft);
            var firstPageSection = document.AddSection();
            firstPageSection.PageSetup.PageFormat = PageFormat.A4;
            new InterviewHeaderPdfWriter(nodes, questionnaire, interview, headquartersConfig, isRightToLeft).Write(firstPageSection);
            DrawDoubleLines(firstPageSection);

            if (identifyedEntities.Count > 0)
            {
                WritePrefilledData(identifyedEntities, questionnaire, interview, document);
                //DrawDoubleLines(firstPageSection);
                document.AddSection().PageSetup.PageFormat = PageFormat.A4;
            }

            var tableOfContents = WriteTableOfContents(document.LastSection);
            nodes.RemoveAll(node => identifyedEntities.Contains(node) || node.Id == questionnaire.CoverPageSectionId);
            WriteInterviewData(nodes, questionnaire, interview, document, tableOfContents, isRightToLeft);

            SetPagesMargins(document, isRightToLeft);
            WriteFooterToAllPages(document, questionnaire, interview, isRightToLeft);
            PdfRtlLayout.UseUprightFontForRightToLeftText(document);
            if (isRightToLeft)
                PdfRtlLayout.ApplyVisualOrder(document);
            
            PdfDocumentRenderer renderer = new PdfDocumentRenderer();
            renderer.Document = document;
            renderer.PdfDocument = pdfDocument;
            renderer.RenderDocument();

            RenderBarCode(pdfDocument.Pages[0], interview, isRightToLeft);

            var memoryStream = new MemoryStream();
            renderer.PdfDocument.Save(memoryStream);
            return memoryStream;
        }

        private IEnumerable<Identity> GetAllInterviewNodes(IStatefulInterview interview, PdfView pdfView)
        {
            if (pdfView == PdfView.Interviewer)
            {
                foreach (var entity in interview.GetUnderlyingInterviewerEntities().Where(interview.IsEnabled))
                    yield return entity;
                
                yield break;
            }
            
            var enabledSectionIds = interview.GetEnabledSections().Select(x => x.Identity);

            foreach (var enabledSectionId in enabledSectionIds)
            {
                var interviewEntities = interview.GetUnderlyingEntitiesForReviewRecursive(enabledSectionId);
                
                foreach (var interviewEntity in interviewEntities.Where(interview.IsEnabled))
                    yield return interviewEntity;
            }
        }

        private void WritePrefilledData(List<Identity> nodes,
            IQuestionnaire questionnaire,
            IStatefulInterview interview,
            Document document)
        {
            var coverSectionTitle = questionnaire.IsCoverPageSupported
                ? interview.GetGroup(new Identity(questionnaire.CoverPageSectionId, RosterVector.Empty)).Title.Text.RemoveHtmlTags()
                : PdfInterviewRes.Cover;

            var section = document.LastSection;
            section.AddParagraph();
            var sectionTitleParagraph = section.AddParagraph();
            sectionTitleParagraph.Style = PdfStyles.SectionHeader;
            sectionTitleParagraph.AddBookmark(coverSectionTitle);
            sectionTitleParagraph.AddWrappedText(coverSectionTitle);

            foreach (Identity node in nodes)
            {
                if (questionnaire.IsQuestion(node.Id))
                {
                    var question = interview.GetQuestion(node);
                    var questionWriter = new QuestionPdfWriter(question, interview, questionnaire, imageFileStorage, googleMapsConfig, attachmentContentService);
                    questionWriter.Write(section.AddParagraph());
                    questionWriter.WriteCoordinates(() => section.AddParagraph());
                    if (question.FailedErrors != null && question.FailedErrors.Any())
                        new ErrorsPdfWriter(question).Write(section.AddParagraph());
                    if (question.FailedWarnings != null && question.FailedWarnings.Any())
                        new WarningsPdfWriter(question).Write(section.AddParagraph());
                    if (question.AnswerComments != null && question.AnswerComments.Any())
                        new CommentsPdfWriter(question).Write(section.AddParagraph());
                    section.AddParagraph();
                    continue;
                }

                if (questionnaire.IsStaticText(node.Id))
                {
                    var staticText = interview.GetStaticText(node);
                    new StaticTextPdfWriter(staticText, interview, questionnaire, attachmentContentService)
                        .Write(section.AddParagraph());
                    if (staticText.FailedErrors != null && staticText.FailedErrors.Any())
                        new ErrorsPdfWriter(staticText).Write(section.AddParagraph());
                    if (staticText.FailedWarnings != null && staticText.FailedWarnings.Any())
                        new WarningsPdfWriter(staticText).Write(section.AddParagraph());
                    section.AddParagraph();
                    continue;
                }

                if (questionnaire.IsVariable(node.Id))
                {
                    var variable = interview.GetVariable(node);
                    new VariablePdfWriter(variable, interview, questionnaire)
                        .Write(section.AddParagraph());
                    section.AddParagraph();
                    continue;
                }

                throw new ArgumentException("Unknown prefilled tree node type for entity " + node);
            }
        }

        private void WriteInterviewData(List<Identity> nodes, IQuestionnaire questionnaire, IStatefulInterview interview,
            Document document, Paragraph tableOfContents, bool isRightToLeft)
        {
            Table? table = null;
            DateTimeOffset? prevDateTime = null;
            var (dateColumn, timeColumn, contentColumn) = QuestionsTableColumns(isRightToLeft);

            foreach (Identity node in nodes)
            {
                if (questionnaire.IsQuestion(node.Id))
                {
                    if (questionnaire.GetQuestionScope(node.Id) != QuestionScope.Hidden)
                    {
                        var questionsTable = table ?? throw new ArgumentException("Table should be created before");
                        var row = questionsTable.AddRow();
                        var question = interview.GetQuestion(node);
                        if (question.AnswerTime.HasValue)
                        {
                            if (question.AnswerTime != null && prevDateTime?.Date != question.AnswerTime.Value.Date)
                                WriteQuestionDate(row[dateColumn].AddParagraph(), question);
                            WriteQuestionTime(row[timeColumn].AddParagraph(), question);
                            prevDateTime = question.AnswerTime;
                        }

                        var answerCell = row[contentColumn];
                        var questionWriter = new QuestionPdfWriter(question, interview, questionnaire, imageFileStorage, googleMapsConfig, attachmentContentService);
                        questionWriter.Write(answerCell.AddParagraph());
                        questionWriter.WriteCoordinates(() =>
                            {
                                answerCell = questionsTable.AddRow()[contentColumn];
                                return answerCell.AddParagraph();
                            });

                        if (question.FailedErrors != null && question.FailedErrors.Any())
                            new ErrorsPdfWriter(question).Write(answerCell.AddParagraph());
                        if (question.FailedWarnings != null && question.FailedWarnings.Any())
                            new WarningsPdfWriter(question).Write(answerCell.AddParagraph());
                        if (question.AnswerComments != null && question.AnswerComments.Any())
                            new CommentsPdfWriter(question).Write(answerCell.AddParagraph());
                        answerCell.AddParagraph();
                    }

                    continue;
                }

                if (questionnaire.IsStaticText(node.Id))
                {
                    var row = table?.AddRow() ?? throw new ArgumentException("Table should be created before");
                        
                    var staticText = interview.GetStaticText(node);
                    new StaticTextPdfWriter(staticText, interview, questionnaire, attachmentContentService)
                        .Write(row[contentColumn].AddParagraph());
                    if (staticText.FailedErrors != null && staticText.FailedErrors.Any())
                        new ErrorsPdfWriter(staticText).Write(row[contentColumn].AddParagraph());
                    if (staticText.FailedWarnings != null && staticText.FailedWarnings.Any())
                        new WarningsPdfWriter(staticText).Write(row[contentColumn].AddParagraph());
                    row[contentColumn].AddParagraph();
                    
                    continue;
                }

                if (questionnaire.IsSubSection(node.Id))
                {
                    var group = interview.GetGroup(node);
                    if (@group is InterviewTreeSection interviewTreeSection)
                    {
                        var section = document.AddSection();
                        section.PageSetup.PageFormat = PageFormat.A4;

                        new SectionPdfWriter(interviewTreeSection)
                            .Write(section.AddParagraph());
                        table = GenerateQuestionsTable(document.LastSection, isRightToLeft);
                        WritePageOfContentRecord(tableOfContents, interviewTreeSection.Title.Text, isRightToLeft);
                    }
                    else
                    {
                        new GroupPdfWriter(group).Write(document.LastSection.AddParagraph());
                        table = GenerateQuestionsTable(document.LastSection, isRightToLeft);
                    }

                    continue;
                }

                if (questionnaire.IsRosterGroup(node.Id))
                {
                    var roster = interview.GetRoster(node);
                    new RosterPdfWriter(roster, questionnaire).Write(document.LastSection.AddParagraph());
                    table = GenerateQuestionsTable(document.LastSection, isRightToLeft);
                    continue;
                }

                if (questionnaire.IsVariable(node.Id))
                    continue;

                throw new ArgumentException("Unknown tree node type for entity " + node);
            }
        }

        private void SetPagesMargins(Document document, bool isRightToLeft)
        {
            foreach (var section in document.Sections.OfType<Section>())
            {
                section.PageSetup.PageFormat = PageFormat.A4;
                
                section.PageSetup.LeftMargin = Unit.FromPoint(isRightToLeft ? EndMargin : StartMargin);
                section.PageSetup.RightMargin = Unit.FromPoint(isRightToLeft ? StartMargin : EndMargin);
                section.PageSetup.TopMargin = Unit.FromPoint(31);
                section.PageSetup.BottomMargin = Unit.FromPoint(37);
                
                section.PageSetup.FooterDistance = Unit.FromPoint(16);
            }
        }

        private const double StartMargin = 37;
        private const double EndMargin = 33;
        private const double BarCodeWidth = 149;

        internal static double GetBarCodeLeft(double pageWidth, bool isRightToLeft) =>
            isRightToLeft ? pageWidth - StartMargin - BarCodeWidth : StartMargin;

        private void RenderBarCode(PdfPage page, IStatefulInterview interview, bool isRightToLeft)
        {
            var interviewKey = interview.GetInterviewKey().ToString();
            XGraphics gfx = XGraphics.FromPdfPage(page);
            BarCode barcode = BarCode.FromType(CodeType.Code3of9Standard, interviewKey);
            barcode.TextLocation = new TextLocation();
            barcode.Text = interviewKey;
            barcode.StartChar = Convert.ToChar("*");
            barcode.EndChar = Convert.ToChar("*");
            barcode.Direction = CodeDirection.LeftToRight;
            XFont fontBarcode = new XFont(DefinePdfStyles.DefaultFonts, 14, XFontStyleEx.Regular);
            var position = new XPoint(GetBarCodeLeft(page.Width.Point, isRightToLeft), Convert.ToDouble(0));
            XSize size = new XSize(BarCodeWidth, Convert.ToDouble(53));
            barcode.Size = size;
            gfx.DrawBarCode(barcode, XBrushes.Black, fontBarcode, position);
        }

        private Paragraph WriteTableOfContents(Section section)
        {
            var paragraph = section.AddParagraph();
            paragraph.Style = PdfStyles.SectionHeader;
            paragraph.AddLineBreak();
            paragraph.AddText(PdfInterviewRes.TableOfContent);

            var tableOfContent = section.AddParagraph();
            tableOfContent.Style = PdfStyles.TableOfContent;
            return tableOfContent;
        }

        private void WriteFooterToAllPages(Document document, IQuestionnaire questionnaire, IStatefulInterview interview,
            bool isRightToLeft)
        {
            var interviewKey = interview.GetInterviewKey().ToString();

            foreach (var section in document.Sections.OfType<Section>())
                WriteFooter(section, questionnaire.Title, interviewKey, isRightToLeft);
        }

        internal static void WriteFooter(Section section, string? questionnaireTitle, string interviewKey,
            bool isRightToLeft = false)
        {
            var pageSetup = section.PageSetup;
            PageSetup.GetPageSize(pageSetup.PageFormat, out var pageWidth, out _);
            var contentWidth = pageWidth.Point - pageSetup.LeftMargin.Point - pageSetup.RightMargin.Point;

            // columns have fixed widths, so a long title is wrapped inside its column and does not move page number and key
            var table = section.Footers.Primary.AddTable();
            table.Format.Font.Size = Unit.FromPoint(6);
            table.LeftPadding = Unit.FromPoint(0);
            table.RightPadding = Unit.FromPoint(0);
            table.Borders.Top.Style = BorderStyle.DashLargeGap;
            table.Borders.Top.Width = Unit.FromPoint(1);
            table.AddColumn(Unit.FromPoint(FooterSideColumnWidth));
            table.AddColumn(Unit.FromPoint(contentWidth - 2 * FooterSideColumnWidth));
            table.AddColumn(Unit.FromPoint(FooterSideColumnWidth));
            var row = table.AddRow();
            var startCell = row.Cells[isRightToLeft ? 2 : 0];
            var endCell = row.Cells[isRightToLeft ? 0 : 2];

            Paragraph pageNumber = startCell.AddParagraph();
            pageNumber.Format.Alignment = isRightToLeft ? ParagraphAlignment.Right : ParagraphAlignment.Left;
            // fields are placed from left to right, so "1 of 5" is written in the visual order
            if (isRightToLeft)
            {
                pageNumber.AddNumPagesField();
                pageNumber.AddText(PdfInterviewRes.PageOf);
                pageNumber.AddPageField();
            }
            else
            {
                pageNumber.AddPageField();
                pageNumber.AddText(PdfInterviewRes.PageOf);
                pageNumber.AddNumPagesField();
            }

            Paragraph centerFooter = row.Cells[1].AddParagraph();
            centerFooter.Format.Alignment = ParagraphAlignment.Center;
            centerFooter.AddText(ShortenFooterTitle(questionnaireTitle));

            Paragraph interviewKeyFooter = endCell.AddParagraph();
            interviewKeyFooter.Format.Alignment = isRightToLeft ? ParagraphAlignment.Left : ParagraphAlignment.Right;
            interviewKeyFooter.AddText(interviewKey);
        }

        // footer must fit the bottom margin of the page and not touch the body, titles can be up to 2000 characters long
        internal const int FooterTitleMaxLength = 150;
        private const double FooterSideColumnWidth = 70;

        internal static string ShortenFooterTitle(string? title)
        {
            if (title == null || title.Length <= FooterTitleMaxLength)
                return title ?? string.Empty;

            var length = FooterTitleMaxLength - 1;
            if (char.IsHighSurrogate(title[length - 1]))
                length--;

            return title[..length].TrimEnd() + "…";
        }

        private void WritePageOfContentRecord(Paragraph paragraph, string text, bool isRightToLeft)
        {
            var title = text.RemoveHtmlTags();
            Hyperlink hyperlink = paragraph.AddHyperlink(title);
            if (isRightToLeft)
            {
                // mirrored record: fields are placed from left to right, so the page number written last is at the right edge
                hyperlink.AddText(PdfRtlText.StartsRightToLeft(title) ? PdfRtlText.ToVisualOrder(title) : title);
                hyperlink.AddText("    ");
                hyperlink.AddPageRefField(title);
            }
            else
            {
                hyperlink.AddPageRefField(title);
                hyperlink.AddTab();
                hyperlink.AddText(title);
            }
            paragraph.AddLineBreak();
        }

        private static readonly double[] QuestionsTableColumnWidths = { 49, 60, 416 };

        internal static (int Date, int Time, int Content) QuestionsTableColumns(bool isRightToLeft) =>
            isRightToLeft ? (2, 1, 0) : (0, 1, 2);

        internal static Table GenerateQuestionsTable(Section section, bool isRightToLeft)
        {
            var table = section.AddTable();
            var widths = isRightToLeft ? QuestionsTableColumnWidths.Reverse() : QuestionsTableColumnWidths;
            foreach (var width in widths)
                table.AddColumn(Unit.FromPoint(width));

            table.Rows.HeightRule = RowHeightRule.Auto;
            return table;
        }

        private void WriteQuestionTime(Paragraph paragraph, InterviewTreeQuestion question)
        {
            if (question.AnswerTime.HasValue)
            {
                paragraph.AddFormattedText(question.AnswerTime.Value.ToString(DateTimeFormat.TimeWithTimezoneFormat),
                    PdfStyles.QuestionAnswerTime);
            }
        }
        
        private void WriteQuestionDate(Paragraph paragraph, InterviewTreeQuestion question)
        {
            if (question.AnswerTime.HasValue)
            {
                paragraph.AddFormattedText(question.AnswerTime.Value.ToString(DateTimeFormat.DateFormat),
                    PdfStyles.QuestionAnswerDate);
            }
        }
        
        private void DrawDoubleLines(Section section)
        {
            var table = section.AddTable();
            table.AddColumn(Unit.FromPoint(525));
            var row = table.AddRow();
            row.Format.Font.Size = Unit.FromPoint(1);
            row.Borders.Bottom = new Border() { Style = BorderStyle.Single, Width = Unit.FromPoint(1)};
            row.Borders.Top = new Border() { Style = BorderStyle.Single, Width = Unit.FromPoint(1)};
        }
    }
}
