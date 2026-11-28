namespace AutoGameKit.Editor.Settings.Enums;

public enum SituationStoreMode
{
    /// <summary>Patterns live in memory for the run only.</summary>
    InMemory,

    /// <summary>qdrant.exe started by the Editor, data in the project's qdrant/ folder (Plan 3.4, 8.1).</summary>
    QdrantLocal,
}
