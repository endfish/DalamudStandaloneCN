using DalamudStandaloneCN.Configuration;
using DalamudStandaloneCN.Infrastructure;

namespace DalamudStandaloneCN.Services;

internal sealed class WatchService(
    GameProcessService gameProcessService,
    InjectionService injectionService,
    StandaloneLogger logger)
{
    public async Task<int> RunAsync(
        StandaloneConfiguration configuration,
        bool noPlugins,
        CancellationToken cancellationToken)
    {
        var attemptedProcessIds = new HashSet<int>();
        string? lastStatus = null;
        logger.Info("开始监控 ffxiv_dx11.exe。按 Ctrl+C 停止。");

        while (!cancellationToken.IsCancellationRequested)
        {
            var processes = gameProcessService.Discover();
            attemptedProcessIds.RemoveWhere(pid => processes.All(process => process.ProcessId != pid));

            if (processes.Count == 0)
            {
                WriteStatusOnce("等待游戏进程……");
            }
            else if (processes.Count > 1)
            {
                WriteStatusOnce($"发现多个游戏进程：{string.Join(", ", processes.Select(static process => process.ProcessId))}。自动模式不会选择目标。");
            }
            else
            {
                var target = processes[0];
                if (target.DalamudState == Models.DalamudModuleState.Loaded)
                {
                    attemptedProcessIds.Add(target.ProcessId);
                    WriteStatusOnce($"PID {target.ProcessId} 已加载 Dalamud，继续监控直到游戏退出。");
                }
                else if (!attemptedProcessIds.Contains(target.ProcessId))
                {
                    var result = await injectionService.InjectAsync(
                        target,
                        configuration,
                        researchMode: false,
                        noPlugins,
                        cancellationToken);
                    attemptedProcessIds.Add(target.ProcessId);

                    if (result.Success)
                        logger.Info(result.Message);
                    else
                        logger.Warn(result.Message);
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(configuration.PollIntervalSeconds), cancellationToken);
        }

        return 0;

        void WriteStatusOnce(string status)
        {
            if (string.Equals(lastStatus, status, StringComparison.Ordinal))
                return;

            lastStatus = status;
            logger.Info(status);
        }
    }
}

