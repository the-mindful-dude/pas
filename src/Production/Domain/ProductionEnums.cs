namespace Studio.Production.Domain;

/// <summary>Lifecycle of a production project.</summary>
public enum ProjectStatus { Draft, Active, Archived }

/// <summary>Lifecycle of a scene within a project.</summary>
public enum SceneStatus { Planned, InProgress, Complete, Archived }

/// <summary>Lifecycle of an individual production shot.</summary>
public enum ShotStatus { Planned, Ready, Generating, Generated, Approved, Rejected, Archived }

/// <summary>Lifecycle of a backend-neutral generation operation.</summary>
public enum GenerationJobStatus { Queued, Running, Succeeded, Failed, Cancelled }

/// <summary>Broad media classification, independent of codecs or generation engines.</summary>
public enum AssetMediaKind { Image, Video, Audio, Other }

/// <summary>How an asset entered the project library.</summary>
public enum AssetOrigin { Imported, Generated, Processed }

/// <summary>How an asset is used by a shot.</summary>
public enum ShotAssetUsage { Reference, Source, Output, Thumbnail, Audio, Other }
