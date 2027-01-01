using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Studio.Production.Application;
using Studio.Production.Domain;
using Studio.Production.Persistence;

namespace Studio.Tests;

[TestFixture]
public sealed class ProductionWorkspaceRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task UnsavedAggregateMutationsCannotLeakIntoStoredWorkspace()
    {
        InMemoryProductionProjectRepository repository = new();
        ProductionProject created = new(ProjectId.New(), "Original", Now, "Description");
        await repository.AddAsync(created, CancellationToken.None);

        ProductionProject detached = await repository.GetAsync(created.Id, CancellationToken.None);
        detached.Rename("Uncommitted", Now.AddMinutes(1));
        detached.AddScene("Uncommitted scene", Now.AddMinutes(1));

        ProductionProject stored = await repository.GetAsync(created.Id, CancellationToken.None);
        Assert.That(stored.Name, Is.EqualTo("Original"));
        Assert.That(stored.Scenes, Is.Empty);
        Assert.That((await repository.GetVersionedAsync(created.Id, CancellationToken.None)).Version, Is.EqualTo(1));
    }

    [Test]
    public async Task VersionedSaveCommitsDetachedAggregateAndRejectsStaleWriters()
    {
        InMemoryProductionProjectRepository repository = new();
        ProductionProject created = new(ProjectId.New(), "Original", Now);
        await repository.AddAsync(created, CancellationToken.None);
        ProductionProject first = await repository.GetAsync(created.Id, CancellationToken.None);
        ProductionProject stale = await repository.GetAsync(created.Id, CancellationToken.None);

        first.Rename("Committed", Now.AddMinutes(1));
        await repository.SaveAsync(first, 1, CancellationToken.None);
        stale.Rename("Stale overwrite", Now.AddMinutes(2));

        Assert.ThrowsAsync<ProductionConcurrencyException>(async () =>
            await repository.SaveAsync(stale, 1, CancellationToken.None));
        ProductionProjectRecord stored = await repository.GetVersionedAsync(created.Id, CancellationToken.None);
        Assert.That(stored.Project.Name, Is.EqualTo("Committed"));
        Assert.That(stored.Version, Is.EqualTo(2));
    }

    [Test]
    public async Task WorkspaceClonePreservesNestedProductionRecordsAndStableIds()
    {
        InMemoryProductionProjectRepository repository = new();
        ProductionProject project = new(ProjectId.New(), "Nested", Now);
        ProductionScene scene = project.AddScene("Scene 01", Now);
        ProductionShot shot = project.AddShot(scene.Id, "Shot 01", Now);
        project.UpdateShotPrompts(scene.Id, shot.Id, "Aerial establishing shot", "blur", Now);
        await repository.AddAsync(project, CancellationToken.None);

        ProductionProject restored = await repository.GetAsync(project.Id, CancellationToken.None);
        Assert.That(restored.Id, Is.EqualTo(project.Id));
        Assert.That(restored.Scenes.Single().Id, Is.EqualTo(scene.Id));
        Assert.That(restored.Scenes.Single().Shots.Single().Id, Is.EqualTo(shot.Id));
        Assert.That(restored.Scenes.Single().Shots.Single().Prompt, Is.EqualTo("Aerial establishing shot"));
    }

    [Test]
    public async Task CancelledRepositoryOperationsDoNotMutateWorkspace()
    {
        InMemoryProductionProjectRepository repository = new();
        ProductionProject project = new(ProjectId.New(), "Stable", Now);
        await repository.AddAsync(project, CancellationToken.None);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await repository.GetAsync(project.Id, cancellation.Token));
        Assert.That((await repository.GetAsync(project.Id, CancellationToken.None)).Name, Is.EqualTo("Stable"));
    }
}
