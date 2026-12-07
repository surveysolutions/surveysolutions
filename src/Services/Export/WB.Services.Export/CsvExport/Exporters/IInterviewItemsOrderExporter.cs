using System;
using System.Collections.Generic;
using WB.Services.Export.Interview.Entities;
using WB.Services.Export.Questionnaire;

namespace WB.Services.Export.CsvExport.Exporters
{
    public interface IInterviewItemsOrderExporter
    {
        string[] GetHeader(QuestionnaireExportStructure exportStructure);
        void WriteHeaders(QuestionnaireExportStructure exportStructure, QuestionnaireDocument questionnaire, string basePath, string dataFileExtension);
        Dictionary<string, List<string[]>> Export(QuestionnaireExportStructure exportStructure, QuestionnaireDocument questionnaire, List<InterviewEntity> interviewEntities, Guid interviewId, string interviewKey);
    }
}
