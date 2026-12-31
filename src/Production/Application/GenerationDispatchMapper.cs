using System;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>Maps domain generation history into the backend-neutral dispatch port contract.</summary>
public static class GenerationDispatchMapper
{
    public static GenerationDispatchRequest From(ProductionGenerationJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new(
            job.Id,
            job.ProjectId,
            job.EngineKey,
            job.Prompt,
            job.NegativePrompt,
            job.Settings,
            job.SceneId,
            job.ShotId);
    }
}
