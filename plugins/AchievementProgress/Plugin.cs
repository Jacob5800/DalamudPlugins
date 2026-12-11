using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AchievementProgress;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/achprogress";
    private static readonly TimeSpan ListWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(5);

    private readonly ShutdownSequence shutdown = new();
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IPluginLog log;
    private readonly WindowSystem windowSystem = new("AchievementProgress");
    private readonly Dalamud.Game.Gui.Dtr.IDtrBarEntry serverBar;
    private readonly MainWindow mainWindow;
    private readonly GameAchievements game;
    private readonly Lazy<AchievementCatalog> catalog;
    private readonly ProgressRequestQueue queue = new();

    private bool scanPending;
    private bool scanFull;
    private DateTime scanRequestedAt;
    private bool dirty;
    private DateTime lastSave = DateTime.MinValue;
    private ulong activeCharacter;

    internal Configuration Config { get; }
    internal AchievementCatalog Catalog => catalog.Value;
    internal GameAchievements Game => game;
    internal Levefarmer Levefarmer { get; }
    internal LeveCatalog Leves => leveCatalog.Value;
    private readonly Lazy<LeveCatalog> leveCatalog;
    internal HuntingLogRunner Hunter { get; }
    internal HuntingLogCatalog HuntLogs => huntCatalog.Value;
    private readonly Lazy<HuntingLogCatalog> huntCatalog;
    internal ProgressRequestQueue Queue => queue;
    internal bool ScanPending => scanPending;
    internal bool LoggedIn => clientState.IsLoggedIn && playerState.ContentId != 0;
    internal int RepliesThisSession { get; private set; }
    internal int SentThisSession { get; private set; }
    internal string Status { get; private set; } = "Press Scan to read your achievement progress.";

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IFramework framework,
        IClientState clientState, IPlayerState playerState, IDataManager data, IGameInteropProvider interop, IDtrBar dtrBar, IObjectTable objects, ICondition condition, IChatGui chat, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.framework = framework;
        this.clientState = clientState;
        this.playerState = playerState;
        this.log = log;

        Config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Normalize();
        queue.Delay = TimeSpan.FromMilliseconds(Config.RequestDelayMs);
        catalog = new Lazy<AchievementCatalog>(() => new AchievementCatalog(data));
        game = new GameAchievements(interop, log);
        leveCatalog = new Lazy<LeveCatalog>(() => new LeveCatalog(data));
        Levefarmer = new Levefarmer(pluginInterface, data, objects, clientState, condition, chat, log, () => leveCatalog.Value);
        huntCatalog = new Lazy<HuntingLogCatalog>(() => new HuntingLogCatalog(data));
        Hunter = new HuntingLogRunner(pluginInterface, objects, clientState, condition, chat, log, () => huntCatalog.Value, () => leveCatalog.Value);

        mainWindow = new MainWindow(this);
        windowSystem.AddWindow(mainWindow);
        serverBar = dtrBar.Get("Achievement Progress", "AP");
        serverBar.Tooltip = "Toggle Achievement Progress";
        serverBar.OnClick = _ => ToggleWindow();
        serverBar.Shown = Config.ShowServerBar;
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenMainUi += ToggleWindow;
        pluginInterface.UiBuilder.OpenConfigUi += ToggleWindow;
        commandManager.AddHandler(Command, new CommandInfo((_, args) =>
        {
            if (args.Trim().Equals("huntpos", StringComparison.OrdinalIgnoreCase))
                Hunter.PrintApproachPosition();
            else
                ToggleWindow();
        })
        {
            HelpMessage = "Show achievement progress. Use /achprogress huntpos to report a Hunting Log approach position.",
        });
        framework.Update += OnUpdate;
        clientState.Logout += OnLogout;
    }

    public void Dispose()
    {
        var failures = shutdown.Run(
            ("Framework listener", () => { framework.Update -= OnUpdate; }),
            ("Logout listener", () => { clientState.Logout -= OnLogout; }),
            ("Levefarmer", () => { Levefarmer.Dispose(); }),
            ("Hunting log", () => { Hunter.Dispose(); }),
            ("Progress hook", () => { game.Dispose(); }),
            ("Draw listener", () => { pluginInterface.UiBuilder.Draw -= windowSystem.Draw; }),
            ("Main UI listener", () => { pluginInterface.UiBuilder.OpenMainUi -= ToggleWindow; }),
            ("Config UI listener", () => { pluginInterface.UiBuilder.OpenConfigUi -= ToggleWindow; }),
            ("Command", () => { commandManager.RemoveHandler(Command); }),
            ("Server bar", () => { serverBar.OnClick = null; serverBar.Remove(); }),
            ("Windows", () => { windowSystem.RemoveAllWindows(); }),
            ("Save", () => { if (dirty) pluginInterface.SavePluginConfig(Config); }));
        foreach (var (step, error) in failures) log.Error(error, "Shutdown cleanup failed: {Step}; remaining cleanup attempted.", step);
    }

    private void ToggleWindow() => mainWindow.Toggle();

    /// <summary>Saved progress for the logged-in character.</summary>
    internal IReadOnlyDictionary<uint, ProgressRecord> CurrentProgress
    {
        get
        {
            var id = playerState.ContentId;
            if (id == 0) return new Dictionary<uint, ProgressRecord>();
            if (!Config.Progress.TryGetValue(id, out var map))
            {
                map = new Dictionary<uint, ProgressRecord>();
                Config.Progress[id] = map;
            }
            return map;
        }
    }

    internal ulong CurrentCharacterKey => playerState.ContentId;

    internal void SetServerBarVisible(bool visible)
    {
        Config.ShowServerBar = visible;
        serverBar.Shown = visible;
        SaveSoon();
    }

    internal void SaveSoon() => dirty = true;

    internal void ApplyRequestDelay() => queue.Delay = TimeSpan.FromMilliseconds(Config.RequestDelayMs);

    /// <summary>
    /// Loads the completion and near-completion lists, then queues progress requests. A quick scan asks only
    /// about the game's near-completion picks; a full scan also covers every incomplete counter achievement
    /// in the enabled categories whose saved progress is missing or stale.
    /// </summary>
    internal void StartScan(bool full)
    {
        if (!LoggedIn) { Status = "Log in to a character first."; return; }
        game.RequestLists();
        scanPending = true;
        scanFull = full;
        scanRequestedAt = DateTime.UtcNow;
        Status = "Loading the achievement lists from the server...";
    }

    internal void RefreshOne(uint id) => queue.Enqueue(id, front: true);

    internal void RefreshMany(IEnumerable<uint> ids)
    {
        foreach (var id in ids.Reverse()) queue.Enqueue(id, front: true);
    }

    internal void StopRequests()
    {
        queue.Clear();
        scanPending = false;
        Status = "Requests stopped.";
    }

    private void OnLogout(int type, int code)
    {
        Levefarmer.Stop("Stopped at logout.");
        Hunter.Stop("Stopped at logout.");
        queue.Clear();
        scanPending = false;
        activeCharacter = 0;
        if (dirty) { pluginInterface.SavePluginConfig(Config); dirty = false; }
    }

    private void OnUpdate(IFramework _)
    {
        try
        {
            var now = DateTime.UtcNow;
            if (!LoggedIn) return;
            if (activeCharacter != playerState.ContentId)
            {
                activeCharacter = playerState.ContentId;
                queue.Clear();
                scanPending = false;
            }

            Levefarmer.Update(Config);
            if (Levefarmer.Running && Hunter.Running) Hunter.Stop("Stopped: the Levefarmer is running.");
            Hunter.Update(Config);
            foreach (var reply in game.DrainReplies()) Record(reply, now);

            if (scanPending && ((game.CompletedLoaded && game.NearLoaded) || now - scanRequestedAt > ListWait))
            {
                scanPending = false;
                QueueScan(now);
            }

            if (queue.NextToSend(now) is { } id)
            {
                game.RequestProgress(id);
                SentThisSession++;
            }
            else if (queue.InFlight is null && queue.Count == 0 && Status.StartsWith("Reading progress", StringComparison.Ordinal))
            {
                Status = queue.TimedOut > 0
                    ? $"Scan finished; {queue.TimedOut} request(s) got no reply."
                    : "Scan finished.";
            }

            if (dirty && now - lastSave > SaveEvery)
            {
                pluginInterface.SavePluginConfig(Config);
                dirty = false;
                lastSave = now;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "Achievement Progress update failed.");
            Status = "Something failed; see /xllog.";
            queue.Clear();
            scanPending = false;
        }
    }

    private void Record(ProgressReply reply, DateTime now)
    {
        queue.Complete(reply.Id, now);
        if (reply.Max == 0) return;
        var map = (Dictionary<uint, ProgressRecord>)CurrentProgress;
        map[reply.Id] = new ProgressRecord { Current = reply.Current, Max = reply.Max, ObservedUtc = now };
        RepliesThisSession++;
        dirty = true;
    }

    private void QueueScan(DateTime now)
    {
        var listNote = (game.CompletedLoaded, game.NearLoaded) switch
        {
            (true, true) => string.Empty,
            (false, _) => " The completion list did not load; open the game's Achievements window once and scan again.",
            (true, false) => " The game's Near Completion list did not load; only your enabled categories are scanned.",
        };

        var ids = ProgressQuery.ScanOrder(Catalog.All, CurrentProgress, game.IsComplete, game.IsNearCompletion,
            Config.ExcludedCategories, scanFull, TimeSpan.FromHours(Config.RescanAfterHours), now);
        foreach (var id in ids) queue.Enqueue(id);

        var eta = TimeSpan.FromMilliseconds((double)queue.Count * Config.RequestDelayMs);
        Status = queue.Count == 0
            ? "Everything is up to date." + listNote
            : $"Reading progress for {queue.Count} achievement(s), about {Format(eta)}.{listNote}";
    }

    internal static string Format(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes}m"
        : span.TotalMinutes >= 1 ? $"{(int)span.TotalMinutes}m {span.Seconds}s"
        : $"{Math.Max(0, span.Seconds)}s";
}
