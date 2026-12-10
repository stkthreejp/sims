using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SIMS.Application.DTOs.Tasks;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class TaskQueueAndDelegationTests
{
    [Fact]
    public async Task GetUnassigned_ReturnsOnlyOpenVisibleUnassignedTasks()
    {
        var (db, svc) = Create();
        var type = new TaskType { Name = "Review" };
        var assignee = NewUser("Ann");
        db.AddRange(type, assignee,
            NewTask(type, null, TaskInstanceStatus.Open),                        // yes
            NewTask(type, null, TaskInstanceStatus.Blocked),                     // yes
            NewTask(type, assignee.Id, TaskInstanceStatus.Open),                 // assigned
            NewTask(type, null, TaskInstanceStatus.Closed),                      // closed
            NewTask(type, null, TaskInstanceStatus.Open, DateTime.UtcNow.AddDays(30))); // not visible yet
        await db.SaveChangesAsync();

        var result = (await svc.GetUnassignedAsync()).ToList();

        Assert.Equal(2, result.Count);
        Assert.All(result, t => Assert.Null(t.AssignedUserId));
    }

    [Fact]
    public async Task CreateDelegation_ForwardsQueueAndRejectsOverlapAndChains()
    {
        var (db, svc) = Create();
        var away = NewUser("Away");
        var cover = NewUser("Cover");
        var third = NewUser("Third");
        var type = new TaskType { Name = "Review" };
        db.AddRange(away, cover, third, type, NewTask(type, away.Id, TaskInstanceStatus.Open));
        await db.SaveChangesAsync();

        var start = DateTime.UtcNow.AddHours(-1);
        var end = DateTime.UtcNow.AddDays(5);
        var created = await svc.CreateDelegationAsync(away.Id,
            new UserDelegationCreateDto { DelegateToUserId = cover.Id, StartDate = start, EndDate = end });

        Assert.True(created.IsSuccess, created.ErrorMessage);
        Assert.True(created.Value!.IsCurrent);
        Assert.Equal("Cover Test", created.Value.DelegateToUserName);
        Assert.Single(await svc.GetQueueAsync(cover.Id));

        var overlap = await svc.CreateDelegationAsync(away.Id,
            new UserDelegationCreateDto { DelegateToUserId = third.Id, StartDate = start, EndDate = end });
        Assert.Equal("OVERLAP", overlap.ErrorCode);

        var chain = await svc.CreateDelegationAsync(third.Id,
            new UserDelegationCreateDto { DelegateToUserId = away.Id, StartDate = start, EndDate = end });
        Assert.Equal("DELEGATE_AWAY", chain.ErrorCode);

        var self = await svc.CreateDelegationAsync(away.Id,
            new UserDelegationCreateDto { DelegateToUserId = away.Id, StartDate = start, EndDate = end });
        Assert.Equal("VALIDATION", self.ErrorCode);
    }

    [Fact]
    public async Task EndDelegation_OnlyOwnerOrManager_AndStopsForwarding()
    {
        var (db, svc) = Create();
        var away = NewUser("Away");
        var cover = NewUser("Cover");
        var type = new TaskType { Name = "Review" };
        db.AddRange(away, cover, type, NewTask(type, away.Id, TaskInstanceStatus.Open));
        await db.SaveChangesAsync();
        var created = await svc.CreateDelegationAsync(away.Id, new UserDelegationCreateDto
        {
            DelegateToUserId = cover.Id, StartDate = DateTime.UtcNow.AddHours(-1), EndDate = DateTime.UtcNow.AddDays(1),
        });

        var denied = await svc.EndDelegationAsync(created.Value!.Id, cover.Id, canManageOthers: false);
        Assert.Equal("FORBIDDEN", denied.ErrorCode);

        var ended = await svc.EndDelegationAsync(created.Value.Id, away.Id, canManageOthers: false);
        Assert.True(ended.IsSuccess);
        Assert.Empty(await svc.GetQueueAsync(cover.Id));
        Assert.Empty(await svc.GetDelegationsAsync(away.Id));
    }

    private static (ApplicationDbContext, TaskInstanceService) Create()
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        var sp = new ServiceCollection().AddSingleton<DbContext>(db).BuildServiceProvider();
        return (db, new TaskInstanceService(sp, new NoOpWorkflowEngine()));
    }

    private static User NewUser(string first) => new()
    {
        Id = Guid.NewGuid(),
        FirstName = first,
        LastName = "Test",
        UserName = $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local",
        Email = $"{first.ToLowerInvariant()}@test.local",
    };

    private static TaskInstance NewTask(TaskType type, Guid? assignee, TaskInstanceStatus status, DateTime? visibleFrom = null) => new()
    {
        TaskTypeId = type.Id,
        EntityType = TaskEntityType.Submission,
        EntityId = Guid.NewGuid(),
        AssignedUserId = assignee,
        Status = status,
        DueDate = DateTime.UtcNow.AddDays(3),
        VisibleFrom = visibleFrom,
    };

    private sealed class NoOpWorkflowEngine : IWorkflowEngineService
    {
        public Task FireEventAsync(string eventName, TaskEntityType entityType, Guid entityId, Dictionary<string, object> context)
            => System.Threading.Tasks.Task.CompletedTask;

        public Task FireStepCompletedAsync(Guid completedStepId, TaskEntityType entityType, Guid entityId, Dictionary<string, object> context)
            => System.Threading.Tasks.Task.CompletedTask;
    }
}
