using AutoGameKit.Agent;
using AutoGameKit.Agent.Advisors;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Processes;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Agent.Situations.QdrantStore;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Settings.Enums;
using AutoGameKit.Qdrant.Hosting.Models;
using AutoGameKit.Runtime.Agent;
using AutoGameKit.Vision.Embedding;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Editor.Agents;

/// <summary>
/// Builds the <see cref="AgentStuckHandler"/> of a run from <see cref="EditorSettings"/>: only when an AI is
/// configured (API key, or a CLI). The API key comes from the user settings, never from the project.
/// </summary>
public sealed class AgentHandlerFactory(ILoggerFactory loggerFactory)
{
    /// <summary>True when <paramref name="settings"/> asks for an AI and has what it needs.</summary>
    public static bool IsConfigured(EditorSettings settings) => settings.AiMode switch
    {
        AiMode.None => false,
        AiMode.ClaudeApi => !string.IsNullOrWhiteSpace(SecretProtector.Unprotect(settings.ClaudeApiKeyProtected)),
        _ => true,
    };

    /// <summary>Null when no AI is configured (the run keeps the default stuck handler).</summary>
    public async Task<AgentResources?> CreateAsync(EditorSettings settings, string? projectDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsConfigured(settings))
            return null;

        List<object> owned = [];
        try
        {
            HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };
            owned.Add(http);
            ClipImageEmbedder embedder = await ClipImageEmbedder.CreateAsync(new ModelCache(null, http), cancellationToken: cancellationToken);
            owned.Add(embedder);

            ISituationStore store;
            string storeName;
            if (settings.SituationStore == SituationStoreMode.QdrantLocal && projectDirectory is not null)
            {
                QdrantSituationStoreHost host = await QdrantSituationStoreHost.OpenAsync(
                    new QdrantConnectionOptions
                    {
                        Mode = QdrantMode.Local,
                        Local = new QdrantHostOptions
                        {
                            InstallDirectory = settings.QdrantInstallDirectory ?? Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoGameKit", "qdrant"),
                            ProjectDirectory = projectDirectory,
                        },
                    },
                    new QdrantSituationStoreOptions { Dimension = embedder.Dimension },
                    http, loggerFactory, cancellationToken: cancellationToken);
                owned.Add(host);
                store = host.Store;
                storeName = "qdrant (local)";
            }
            else
            {
                store = new InMemorySituationStore();
                storeName = "in-memory";
            }

            IVisionAdvisor advisor = CreateAdvisor(settings);
            if (advisor is IDisposable disposableAdvisor)
                owned.Add(disposableAdvisor);

            AgentStuckHandler handler = new(embedder, store, advisor,
                new StuckResolverOptions { ProjectDirectory = projectDirectory }, loggerFactory: loggerFactory);
            return new AgentResources(handler, $"AI stuck handler: {advisor.Name}, store {storeName}", owned);
        }
        catch
        {
            await new AgentResources(null!, "", owned).DisposeAsync();
            throw;
        }
    }

    private IVisionAdvisor CreateAdvisor(EditorSettings settings) => settings.AiMode switch
    {
        AiMode.ClaudeApi => new ClaudeApiVisionAdvisor(
            new ClaudeApiOptions
            {
                ApiKey = SecretProtector.Unprotect(settings.ClaudeApiKeyProtected)!,
                Model = string.IsNullOrWhiteSpace(settings.AiModel) ? ClaudeApiOptions.DefaultModel : settings.AiModel,
            },
            logger: loggerFactory.CreateLogger<ClaudeApiVisionAdvisor>()),
        AiMode.ClaudeCli => new ClaudeCliVisionAdvisor(new ProcessRunner(), new ClaudeCliOptions
        {
            ExecutablePath = string.IsNullOrWhiteSpace(settings.CliExecutablePath) ? "claude" : settings.CliExecutablePath,
            Model = string.IsNullOrWhiteSpace(settings.AiModel) ? null : settings.AiModel,
        }),
        AiMode.CodexCli => new CodexCliVisionAdvisor(new ProcessRunner(), new CodexCliOptions
        {
            ExecutablePath = string.IsNullOrWhiteSpace(settings.CliExecutablePath) ? "codex" : settings.CliExecutablePath,
            Model = string.IsNullOrWhiteSpace(settings.AiModel) ? null : settings.AiModel,
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.AiMode, "No AI configured."),
    };
}
