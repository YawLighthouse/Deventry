using Deventry.Core.Claude;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.Core.Copilot;

public sealed record CopilotLaunchOptions
{
    public required CopilotStartOptions Start { get; init; }

    public IReadOnlyDictionary<string, string?> EnvironmentOverrides { get; init; } = new Dictionary<string, string?>();

    /// <summary>The Auto routing preference (<c>--auto-tier</c>), for a session whose model is Auto; null for Copilot's default.</summary>
    public string? AutoTier { get; init; }

    public string? ProtocolLogPath { get; init; }
}

public interface ICopilotSessionFactory
{
    Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default);
}

/// <summary>Starts the installed Copilot CLI's ACP endpoint for one tab.</summary>
public sealed class CopilotSessionFactory(
    string copilotPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    ILoggerFactory? loggerFactory = null,
    UserEnvironment? environment = null) : ICopilotSessionFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;

    public string CopilotPath => copilotPath;

    public async Task<CopilotSession> StartAsync(CopilotLaunchOptions options, CancellationToken cancellationToken = default)
    {
        var userEnvironment = environment is null ? null : await environment.GetAsync(cancellationToken).ConfigureAwait(false);
        var overrides = options.EnvironmentOverrides.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        overrides["COPILOT_AUTO_UPDATE"] = "false";
        var args = new List<string> { "--acp", "--stdio", "--no-auto-update" };
        if (options.AutoTier is { Length: > 0 } tier)
        {
            args.AddRange(["--auto-tier", tier]);
        }
        if (options.Start.Effort is { Length: > 0 } effort)
        {
            args.AddRange(["--reasoning-effort", effort]);
        }
        var spec = new ProcessStartSpec(copilotPath, args)
        {
            WorkingDirectory = options.Start.WorkingDirectory,
            Environment = ClaudeEnvironment.From(userEnvironment, overrides),
            TrackProcessTree = true,
        };
        var log = options.ProtocolLogPath is { } logPath ? new ProtocolLog(logPath, timeProvider) : null;
        IClaudeTransport transport;
        try
        {
            transport = new ProcessClaudeTransport(launcher.Start(spec), _loggerFactory.CreateLogger<ProcessClaudeTransport>());
        }
        catch
        {
            log?.Dispose();
            throw;
        }
        if (log is not null)
        {
            transport = new LoggingTransport(transport, log);
        }
        var session = new CopilotSession(transport, timeProvider, _loggerFactory.CreateLogger<CopilotSession>());
        try
        {
            await session.StartAsync(options.Start, cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
