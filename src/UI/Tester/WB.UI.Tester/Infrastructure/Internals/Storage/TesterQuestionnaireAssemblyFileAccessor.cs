using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using WB.Core.Infrastructure.FileSystem;
using WB.Core.SharedKernels.DataCollection.Implementation.Accessors;
using WB.Core.SharedKernels.DataCollection.Implementation.Entities;

namespace WB.UI.Tester.Infrastructure.Internals.Storage
{
    public class TesterQuestionnaireAssemblyAccessor : IQuestionnaireAssemblyAccessor
    {
        private readonly IFileSystemAccessor fileSystemAccessor;

        private readonly string assemblyStorageDirectory;
        private readonly HashSet<Guid> storedQuestionnaires = new HashSet<Guid>();
        private readonly object storeLock = new object();

        public TesterQuestionnaireAssemblyAccessor(string assemblyStorageDirectory, IFileSystemAccessor fileSystemAccessor)
        {
            this.fileSystemAccessor = fileSystemAccessor;
            this.assemblyStorageDirectory = assemblyStorageDirectory;
        }
        
        public void StoreAssembly(Guid questionnaireId, long questionnaireVersion, byte[] assembly)
        {
            throw new NotImplementedException();
        }

        public Task StoreAssemblyAsync(QuestionnaireIdentity questionnaireIdentity, byte[] assembly)
        {
            throw new NotImplementedException();
        }

        public Assembly LoadAssembly(Guid questionnaireId, long questionnaireVersion)
        {
            var path = CheckAndGetFullPathToAssemblyOrEmpty(questionnaireId, questionnaireVersion);
            if (string.IsNullOrEmpty(path))
                return null;

            //please don't use LoadFile or Load here, but use LoadFrom
            //dependent assemblies could not be resolved
            return Assembly.LoadFrom(path);
        }

        public void StoreAssembly(Guid questionnaireId, long questionnaireVersion, string assemblyAsBase64String)
        {
            string folderName = this.GetFolderNameForTemplate(questionnaireId);
            string pathToFolder = this.fileSystemAccessor.CombinePath(this.assemblyStorageDirectory, folderName);

            lock (this.storeLock)
            {
                if (!this.fileSystemAccessor.IsDirectoryExists(pathToFolder))
                {
                    this.fileSystemAccessor.CreateDirectory(pathToFolder);
                }
                else if (!this.storedQuestionnaires.Contains(questionnaireId))
                {
                    //assemblies of previous versions stored during this app run are kept for interviews created from them
                    //we are trying to delete assemblies left from previous app runs
                    foreach (var file in this.fileSystemAccessor.GetFilesInDirectory(pathToFolder))
                    {
                        try
                        {
                            this.fileSystemAccessor.DeleteFile(file);
                        }
                        catch
                        {
                            //ignore locked files
                        }
                    }
                }

                var pathToSaveAssembly = this.GetPathToAssembly(questionnaireId, questionnaireVersion);

                this.fileSystemAccessor.WriteAllBytes(pathToSaveAssembly, Convert.FromBase64String(assemblyAsBase64String));

                this.fileSystemAccessor.MarkFileAsReadonly(pathToSaveAssembly);

                this.storedQuestionnaires.Add(questionnaireId);
            }
        }

        public void RemoveAssembly(Guid questionnaireId, long questionnaireVersion)
        {
            var assemblyPath = this.CheckAndGetFullPathToAssemblyOrEmpty(questionnaireId, questionnaireVersion);
            if (string.IsNullOrEmpty(assemblyPath))
                return;

            try
            {
                this.fileSystemAccessor.DeleteFile(assemblyPath);
            }
            catch
            {
                //ignore locked files
            }
        }

        public void RemoveAssembly(QuestionnaireIdentity questionnaireIdentity)
        {
            throw new NotImplementedException();
        }

        public string GetAssemblyAsBase64String(Guid questionnaireId, long questionnaireVersion)
        {
            byte[] assemblyAsByteArray = this.GetAssemblyAsByteArray(questionnaireId, questionnaireVersion);

            if (assemblyAsByteArray == null)
                return null;

            return Convert.ToBase64String(assemblyAsByteArray);
        }

        public byte[] GetAssemblyAsByteArray(Guid questionnaireId, long questionnaireVersion)
        {
            var assemblyPath = this.CheckAndGetFullPathToAssemblyOrEmpty(questionnaireId, questionnaireVersion);
            if (string.IsNullOrEmpty(assemblyPath))
                return null;

            return this.fileSystemAccessor.ReadAllBytes(assemblyPath);
        }

        private string GetFolderNameForTemplate(Guid questionnaireId)
        {
            return $"dir-{questionnaireId}";
        }

        private string GetPathToAssembly(Guid questionnaireId, long questionnaireVersion)
        {
            var folderName = this.GetFolderNameForTemplate(questionnaireId);
            var pathToFolder = this.fileSystemAccessor.CombinePath(this.assemblyStorageDirectory, folderName);
            return this.fileSystemAccessor.CombinePath(pathToFolder, $"{questionnaireVersion}.dll");
        }

        public string CheckAndGetFullPathToAssemblyOrEmpty(Guid questionnaireId, long questionnaireVersion)
        {
            var assemblyPath = this.GetPathToAssembly(questionnaireId, questionnaireVersion);
            return this.fileSystemAccessor.IsFileExists(assemblyPath) ? assemblyPath : string.Empty;
        }

        public bool IsQuestionnaireAssemblyExists(Guid questionnaireId, long questionnaireVersion)
        {
            var assemblyPath = this.CheckAndGetFullPathToAssemblyOrEmpty(questionnaireId, questionnaireVersion);
            return !string.IsNullOrEmpty(assemblyPath);
        }
    }
}
