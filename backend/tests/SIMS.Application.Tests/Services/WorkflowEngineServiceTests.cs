using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class WorkflowEngineServiceTests
{
    private const string IssuedEvent = "policy.transaction.issued";

    [Fact]
    public async Task FireEvent_CreatesTaskWithRecordAssigneeFormulasAndLink()
    {
        var f = await Fixture.CreateAsync(
            condition: "TransactionType=Endorsement",
            assignee: "Underwriter",
            dueFormula: "ExpirationDate-90d",
            visibleFromFormula: "[ExpirationDate] - 120d");

        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id,
            new Dictionary<string, object> { ["Status"] = "Issued" });

        var task = Assert.Single(await f.Db.Set<TaskInstance>().ToListAsync());
        Assert.Equal(TaskEntityType.PolicyTransaction, task.EntityType);
        Assert.Equal(f.Transaction.Id, task.EntityId);
        Assert.Equal(f.UnderwriterId, task.AssignedUserId);
        Assert.Equal(new DateTime(2027, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-90), task.DueDate);
        Assert.Equal(new DateTime(2027, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(-120), task.VisibleFrom);
        Assert.Equal($"/policies/{f.Policy.Id}", task.ReferenceUrl);
        Assert.Single(await f.Db.Set<TaskAuditEntry>().Where(a => a.TaskInstanceId == task.Id).ToListAsync());
    }

    [Fact]
    public async Task FireEvent_ConditionNotMet_CreatesNothing()
    {
        var f = await Fixture.CreateAsync(condition: "TransactionType=Cancellation");

        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id, new());

        Assert.Empty(await f.Db.Set<TaskInstance>().ToListAsync());
    }

    [Fact]
    public async Task FireEvent_Twice_DoesNotDuplicateOpenTask()
    {
        var f = await Fixture.CreateAsync();

        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id, new());
        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id, new());

        Assert.Single(await f.Db.Set<TaskInstance>().ToListAsync());
    }

    [Fact]
    public async Task FireEvent_TemplateOnOtherEntityType_CreatesNothing()
    {
        var f = await Fixture.CreateAsync(templateEntityType: TaskEntityType.Policy);

        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id, new());

        Assert.Empty(await f.Db.Set<TaskInstance>().ToListAsync());
    }

    [Fact]
    public async Task FireEvent_NoFormulas_DueInSevenDaysAndVisibleNow()
    {
        var f = await Fixture.CreateAsync(assignee: "AssistantUW");
        var before = DateTime.UtcNow;

        await f.Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, f.Transaction.Id, new());

        var task = Assert.Single(await f.Db.Set<TaskInstance>().ToListAsync());
        Assert.Equal(f.AssistantUwId, task.AssignedUserId);
        Assert.Null(task.VisibleFrom);
        Assert.InRange(task.DueDate, before.AddDays(7), DateTime.UtcNow.AddDays(7));
    }

    [Theory]
    [InlineData("TransactionType=Endorsement", true)]
    [InlineData("TransactionType=endorsement", true)]
    [InlineData("TransactionType!=Endorsement", false)]
    [InlineData("TransactionType=Cancellation|Endorsement", true)]
    [InlineData("TransactionType=Endorsement && State=GA", true)]
    [InlineData("TransactionType=Endorsement && State=LA", false)]
    [InlineData("Missing=Value", false)]
    [InlineData("", true)]
    public void EvaluateCondition_Matches(string condition, bool expected)
    {
        var ctx = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["TransactionType"] = "Endorsement",
            ["State"] = "GA",
        };

        Assert.Equal(expected, WorkflowEngineService.EvaluateCondition(condition, ctx, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("TransactionType")]
    [InlineData("=Endorsement")]
    [InlineData("TransactionType=Endorsement && junk")]
    public void EvaluateCondition_Malformed_FailsClosedWithError(string condition)
    {
        var ctx = new Dictionary<string, object> { ["TransactionType"] = "Endorsement" };

        Assert.False(WorkflowEngineService.EvaluateCondition(condition, ctx, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ResolveAssignedUser_AcceptsKeyFriendlyNameAndLiteral()
    {
        var uw = Guid.NewGuid();
        var auw = Guid.NewGuid();
        var literal = Guid.NewGuid();
        var ctx = new Dictionary<string, object> { ["UnderwriterId"] = uw, ["AssistantUWId"] = auw };

        Assert.Equal(uw, WorkflowEngineService.ResolveAssignedUser("UnderwriterId", ctx));
        Assert.Equal(uw, WorkflowEngineService.ResolveAssignedUser("Underwriter", ctx));
        Assert.Equal(auw, WorkflowEngineService.ResolveAssignedUser("AssistantUW", ctx));
        Assert.Equal(literal, WorkflowEngineService.ResolveAssignedUser(literal.ToString(), ctx));
        Assert.Null(WorkflowEngineService.ResolveAssignedUser("Accounting", ctx));
    }

    [Fact]
    public void Catalog_EventNamesAreUniqueAndCoverLifecycleAndBilling()
    {
        var names = WorkflowEventCatalog.Events.Select(e => e.EventName).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var status in Enum.GetValues<PolicyTransactionStatus>())
        {
            var label = PolicyTransactionLifecycleService.StatusDefinitions.Single(d => d.Status == status).Label;
            var eventName = "policy.transaction." + string.Concat(label.ToLowerInvariant().Split(' ').Select((w, i) => i == 0 ? w : "_" + w));
            Assert.Contains(eventName, names);
        }
        Assert.Contains("policy.transaction.created", names);
        Assert.Contains("quote.status.bound", names);
        Assert.Contains("invoice.created", names);
        Assert.Contains("payment.cash.applied", names);
        Assert.Contains("invoice.paid", names);
        Assert.Contains(WorkflowEventCatalog.FieldsFor("invoice.paid"), f => f.Name == "ReceivedDate");
    }

    private sealed class Fixture
    {
        public required ApplicationDbContext Db { get; init; }
        public required WorkflowEngineService Engine { get; init; }
        public required PolicyTransaction Transaction { get; init; }
        public required Policy Policy { get; init; }
        public Guid UnderwriterId { get; init; }
        public Guid AssistantUwId { get; init; }

        public static async Task<Fixture> CreateAsync(
            string? condition = null,
            string? assignee = null,
            string? dueFormula = null,
            string? visibleFromFormula = null,
            TaskEntityType templateEntityType = TaskEntityType.PolicyTransaction)
        {
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options);

            var uw = Guid.NewGuid();
            var auw = Guid.NewGuid();
            var insured = new Insured { State = "GA" };
            var submission = new Submission { InsuredId = insured.Id, UnderwriterId = uw, AssistantUWId = auw };
            var policy = new Policy
            {
                SubmissionId = submission.Id,
                LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                EffectiveDate = new DateOnly(2026, 12, 1),
                ExpirationDate = new DateOnly(2027, 12, 1),
            };
            var transaction = new PolicyTransaction
            {
                PolicyId = policy.Id,
                TransactionType = TransactionType.Endorsement,
                Status = PolicyTransactionStatus.Issued,
                TransactionNumber = "TXN-1",
                EffectiveDate = new DateOnly(2027, 3, 1),
            };

            var systemEvent = new SystemEvent { EventName = IssuedEvent };
            var taskType = new TaskType
            {
                Name = "Send endorsement",
                AssignedRoleTemplate = assignee,
                DueDateFormula = dueFormula,
                VisibleFromFormula = visibleFromFormula,
            };
            var template = new WorkflowTemplate
            {
                Name = "Endorsement issued",
                TriggerEventId = systemEvent.Id,
                EntityType = templateEntityType,
            };
            var step = new WorkflowStep
            {
                WorkflowTemplateId = template.Id,
                TaskTypeId = taskType.Id,
                StepOrder = 1,
                TriggerCondition = condition,
            };

            db.AddRange(insured, submission, policy, transaction, systemEvent, taskType, template, step);
            await db.SaveChangesAsync();

            var sp = new ServiceCollection().AddSingleton<DbContext>(db).BuildServiceProvider();
            var engine = new WorkflowEngineService(sp, new DueDateFormulaService(sp), NullLogger<WorkflowEngineService>.Instance);

            return new Fixture
            {
                Db = db,
                Engine = engine,
                Transaction = transaction,
                Policy = policy,
                UnderwriterId = uw,
                AssistantUwId = auw,
            };
        }
    }
}
