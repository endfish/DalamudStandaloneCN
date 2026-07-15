using DalamudStandaloneCN.Configuration;
using DalamudStandaloneCN.Infrastructure;
using DalamudStandaloneCN.Models;
using DalamudStandaloneCN.Services;
using DalamudStandaloneCN.Windows;

namespace DalamudStandaloneCN;

internal static class StandaloneApplication
{
    public static int RunGui()
    {
        var paths = StandalonePaths.Create();
        paths.EnsureDirectories();
        using var logger = new StandaloneLogger(paths);

        try
        {
            var configuration = new ConfigurationStore(paths).LoadOrCreate();
            var gameProcessService = new GameProcessService();
            var payloadValidator = new PayloadValidator(paths);
            var injectionService = new InjectionService(paths, payloadValidator, logger);
            Application.Run(new LauncherForm(configuration, gameProcessService, injectionService, logger));
            return 0;
        }
        catch (Exception ex)
        {
            logger.Error(ex.ToString());
            MessageBox.Show(
                $"独立卫月启动失败。\n\n{ex.Message}",
                "Dalamud Standalone CN",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
    }

    public static async Task<int> RunAsync(string[] args)
    {
        var paths = StandalonePaths.Create();
        paths.EnsureDirectories();
        using var logger = new StandaloneLogger(paths);

        try
        {
            var configurationStore = new ConfigurationStore(paths);
            var configuration = configurationStore.LoadOrCreate();
            var gameProcessService = new GameProcessService();
            var payloadValidator = new PayloadValidator(paths);
            var injectionService = new InjectionService(paths, payloadValidator, logger);
            var watchService = new WatchService(gameProcessService, injectionService, logger);
            var importService = new ImportService(paths, logger);

            var command = args.Length == 0 ? "status" : args[0].ToLowerInvariant();
            return command switch
            {
                "init" => RunInitialize(paths, configurationStore, configuration, logger),
                "status" => RunStatus(paths, configuration, gameProcessService, payloadValidator, logger),
                "inject" => await RunInjectAsync(args, configuration, gameProcessService, injectionService, logger),
                "watch" => await RunWatchAsync(args, configuration, watchService, logger),
                "import-xivlaunchercn" => RunImport(args, configuration, importService, logger),
                "help" or "--help" or "-h" => ShowHelp(),
                _ => UnknownCommand(command, logger),
            };
        }
        catch (Exception ex)
        {
            logger.Error(ex.ToString());
            return 1;
        }
    }

    private static int RunInitialize(
        StandalonePaths paths,
        ConfigurationStore configurationStore,
        StandaloneConfiguration configuration,
        StandaloneLogger logger)
    {
        paths.EnsureDirectories();
        paths.EnsureConfiguredDirectories(configuration);
        configurationStore.Save(configuration);
        logger.Info($"Standalone 数据目录已初始化：{paths.HomeDirectory}");
        logger.Info($"配置文件：{paths.StandaloneConfigurationPath}");
        return 0;
    }

    private static int RunStatus(
        StandalonePaths paths,
        StandaloneConfiguration configuration,
        GameProcessService gameProcessService,
        PayloadValidator payloadValidator,
        StandaloneLogger logger)
    {
        logger.Info($"数据目录：{paths.HomeDirectory}");
        logger.Info($"配置文件：{paths.StandaloneConfigurationPath}");

        var payload = payloadValidator.Validate(configuration);
        logger.Info($"Payload：{payload.Layout.PayloadDirectory}");
        logger.Info($"Assets：{payload.Layout.AssetDirectory}");
        logger.Info($"Runtime：{payload.Layout.RuntimeDirectory}");
        if (payload.IsValid)
        {
            logger.Info("本地 Payload 依赖检查通过。");
        }
        else
        {
            foreach (var error in payload.Errors)
                logger.Warn(error);
        }

        logger.Info(
            configuration.SupportedGameVersions.Count == 0
                ? "尚未配置受支持游戏版本。"
                : $"受支持游戏版本：{string.Join(", ", configuration.SupportedGameVersions)}");

        var processes = gameProcessService.Discover();
        if (processes.Count == 0)
        {
            logger.Info("未发现 ffxiv_dx11.exe。 ");
            return payload.IsValid ? 0 : 2;
        }

        foreach (var process in processes)
        {
            logger.Info(
                $"PID={process.ProcessId} Version={process.GameVersion ?? "未知"} Dalamud={process.DalamudState} Exe={process.ExecutablePath ?? "不可读"}");
            if (!string.IsNullOrWhiteSpace(process.InspectionError))
                logger.Warn($"PID {process.ProcessId}：{process.InspectionError}");
        }

        return payload.IsValid ? 0 : 2;
    }

    private static async Task<int> RunInjectAsync(
        string[] args,
        StandaloneConfiguration configuration,
        GameProcessService gameProcessService,
        InjectionService injectionService,
        StandaloneLogger logger)
    {
        if (!TryGetProcessId(args, out var requestedProcessId, out var argumentError))
        {
            logger.Error(argumentError!);
            return 2;
        }

        var researchMode = HasFlag(args, "--research");
        var noPlugins = HasFlag(args, "--no-plugins");
        GameProcessInfo? target;

        if (requestedProcessId.HasValue)
        {
            target = gameProcessService.Find(requestedProcessId.Value);
            if (target is null)
            {
                logger.Error($"PID {requestedProcessId.Value} 不是可用的 ffxiv_dx11 进程。");
                return 3;
            }
        }
        else
        {
            var processes = gameProcessService.Discover();
            if (processes.Count != 1)
            {
                logger.Error(
                    processes.Count == 0
                        ? "未发现游戏进程。"
                        : $"发现多个游戏进程，请使用 --pid 明确指定：{string.Join(", ", processes.Select(static process => process.ProcessId))}");
                return 3;
            }

            target = processes[0];
        }

        var result = await injectionService.InjectAsync(
            target,
            configuration,
            researchMode,
            noPlugins,
            CancellationToken.None);

        if (result.Success)
        {
            logger.Info(result.Message);
            return 0;
        }

        logger.Error(result.Message);
        return result.ExitCode == -1 ? 4 : 5;
    }

    private static async Task<int> RunWatchAsync(
        string[] args,
        StandaloneConfiguration configuration,
        WatchService watchService,
        StandaloneLogger logger)
    {
        if (HasFlag(args, "--research"))
        {
            logger.Error("watch 不支持研究模式。研究模式必须通过 inject --research 手动执行。");
            return 2;
        }

        using var cancellationSource = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationSource.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            return await watchService.RunAsync(
                configuration,
                HasFlag(args, "--no-plugins"),
                cancellationSource.Token);
        }
        catch (OperationCanceledException)
        {
            logger.Info("监控已停止。");
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunImport(
        string[] args,
        StandaloneConfiguration configuration,
        ImportService importService,
        StandaloneLogger logger)
    {
        if (!TryGetOption(args, "--source", out var sourceRoot, out var optionError))
        {
            logger.Error(optionError!);
            return 2;
        }

        var importAll = HasFlag(args, "--all");
        var options = new ImportOptions(
            sourceRoot,
            importAll || HasFlag(args, "--plugins"),
            importAll || HasFlag(args, "--plugin-configs"),
            importAll || HasFlag(args, "--dalamud-config"),
            importAll || HasFlag(args, "--assets"),
            importAll || HasFlag(args, "--runtime"),
            importAll || HasFlag(args, "--payload"),
            HasFlag(args, "--overwrite"),
            HasFlag(args, "--dry-run"));
        return importService.ImportFromXivLauncherCn(configuration, options);
    }

    private static bool TryGetProcessId(string[] args, out int? processId, out string? error)
    {
        processId = null;
        error = null;
        var index = Array.FindIndex(args, static value => string.Equals(value, "--pid", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return true;

        if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var parsed) || parsed <= 0)
        {
            error = "--pid 后必须提供正整数进程 ID。";
            return false;
        }

        processId = parsed;
        return true;
    }

    private static bool HasFlag(IEnumerable<string> args, string flag) =>
        args.Any(value => string.Equals(value, flag, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetOption(
        string[] args,
        string option,
        out string? value,
        out string? error)
    {
        value = null;
        error = null;
        var index = Array.FindIndex(args, candidate => string.Equals(candidate, option, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return true;

        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            error = $"{option} 后必须提供路径。";
            return false;
        }

        value = args[index + 1];
        return true;
    }

    private static int ShowHelp()
    {
        Console.WriteLine("DalamudStandaloneCN");
        Console.WriteLine("  init");
        Console.WriteLine("  status");
        Console.WriteLine("  inject [--pid <PID>] [--no-plugins] [--research]");
        Console.WriteLine("  watch [--no-plugins]");
        Console.WriteLine("  import-xivlaunchercn [--all|--plugins|--plugin-configs|--dalamud-config|--assets|--runtime|--payload] [--source <path>] [--overwrite] [--dry-run]");
        Console.WriteLine("  help");
        return 0;
    }

    private static int UnknownCommand(string command, StandaloneLogger logger)
    {
        logger.Error($"未知命令：{command}");
        ShowHelp();
        return 2;
    }
}
