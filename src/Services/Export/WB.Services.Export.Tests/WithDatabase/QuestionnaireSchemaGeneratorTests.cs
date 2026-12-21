using System;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using NUnit.Framework;
using WB.Services.Export.Infrastructure;
using WB.Services.Export.CsvExport.Exporters;
using WB.Services.Export.Interview;
using WB.Services.Export.InterviewDataStorage;
using WB.Services.Export.InterviewDataStorage.Services;
using WB.Services.Export.Questionnaire;
using WB.Services.Export.Services;
using WB.Services.Infrastructure;
using WB.Services.Infrastructure.Tenant;

namespace WB.Services.Export.Tests.WithDatabase
{
    public class QuestionnaireSchemaGeneratorTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public async Task should_read_container_only_groups_only_for_randomized_exports(bool randomized)
        {
            var connectionOptions = Options.Create(new DbConnectionSettings { DefaultConnection = TestConfig.GetConnectionString() });
            var tenant = new TenantInfo("http://example", Guid.NewGuid().FormatGuid(), "testtenant");
            var context = new TenantContext(null, tenant);
            await using var db = new TenantDbContext(context, connectionOptions, new DbContextOptionsBuilder<TenantDbContext>().Options);
            var generator = new QuestionnaireSchemaGenerator(context, db, new DatabaseSchemaCommandBuilder(), new NullLogger<DatabaseSchemaService>());
            var child = Create.Group(Id.gC, "child");
            child.HideIfDisabled = true;
            var container = Create.Group(Id.gB, "container", child);
            container.RandomizeOrder = randomized;
            container.HideIfDisabled = true;
            var questionnaire = Create.QuestionnaireDocument(Id.gA, variableName: "quest", children: container);
            var interviewId = Guid.NewGuid();

            await using var transaction = await db.Database.BeginTransactionAsync();
            generator.CreateQuestionnaireDbStructure(questionnaire);
            var connection = db.Database.GetDbConnection();
            foreach (var table in questionnaire.DatabaseStructure.GetAllLevelTables())
            {
                foreach (var name in new[] { table.TableName, table.EnablementTableName, table.ValidityTableName })
                    await connection.ExecuteAsync($"insert into \"{name}\" (interview__id) values (@id)", new { id = interviewId });
            }
            await connection.ExecuteAsync($"update \"{child.EnablementTableName}\" set \"{child.ColumnName}\" = false");

            var factory = new InterviewFactory(Mock.Of<ITenantApi<IHeadquartersApi>>(), db);
            var entities = factory.GetInterviewEntities(new[] { interviewId }, questionnaire).ToList();
            if (!randomized)
            {
                entities.Should().BeEmpty();
                return;
            }

            entities.Single(e => e.Identity.Id == container.PublicKey).IsEnabled.Should().BeTrue();
            entities.Single(e => e.Identity.Id == child.PublicKey).IsEnabled.Should().BeFalse();
            var rows = new InterviewItemsOrderExporter(Mock.Of<ICsvWriter>())
                .Export(Create.QuestionnaireExportStructure(questionnaire), questionnaire, entities, interviewId, "key")["rnd__order"];
            rows.Select(row => row[4]).Should().Equal(container.PublicKey.FormatGuid());
        }

        [Test]
        public async Task DropTenantSchemaAsyncTest()
        {
            var connectionOptions = Options.Create(new DbConnectionSettings
            {
                DefaultConnection = TestConfig.GetConnectionString()
            });

            var tenant = new TenantInfo("http://example", Guid.NewGuid().FormatGuid(), "testTenant");

            var ctx = new TenantContext(null, tenant);

            var optionsBuilder = new DbContextOptionsBuilder<TenantDbContext>();
            optionsBuilder.UseNpgsql(connectionOptions.Value.DefaultConnection,
                b => { b.MigrationsHistoryTable("__migrations", tenant.SchemaName());});
            var db = new TenantDbContext(ctx, connectionOptions, optionsBuilder.Options, Mock.Of<ILogger<TenantDbContext>>());
            var generator = new QuestionnaireSchemaGenerator(ctx, db, new DatabaseSchemaCommandBuilder(),
                  new NullLogger<DatabaseSchemaService>());

            await using (var tr = await db.Database.BeginTransactionAsync())
            {
                generator.CreateQuestionnaireDbStructure(Create.QuestionnaireDocument());
                await tr.CommitAsync();
            }

            await using (var tr = await db.Database.BeginTransactionAsync())
            {
                await generator.DropTenantSchemaAsync(tenant.Name);
                var schemas = await db.Database.GetDbConnection().QueryAsync<string>("select nspname from pg_catalog.pg_namespace");

                Assert.That(schemas, Is.Not.Contain(tenant.SchemaName()));

                await tr.RollbackAsync();
            }
        }
    }
}
