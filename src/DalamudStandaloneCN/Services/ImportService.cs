using DalamudStandaloneCN.Configuration;
using DalamudStandaloneCN.Infrastructure;

namespace DalamudStandaloneCN.Services;

internal sealed class ImportService(StandalonePaths paths, StandaloneLogger logger)
{
    public int ImportFromXivLauncherCn(StandaloneConfiguration configuration, ImportOptions options)
    {
        var sourceRoot = Path.GetFullPath(
            options.SourceRoot ??
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "XIVLauncherCN"));

        if (!Directory.Exists(sourceRoot))
        {
            logger.Error($"XIVLauncherCN 源目录不存在：{sourceRoot}");
            return 2;
        }

        var components = new List<ImportComponent>();
        if (options.Plugins)
            components.Add(new("插件", Path.Combine(sourceRoot, "installedPlugins"), paths.InstalledPluginsDirectory, true));
        if (options.PluginConfigurations)
            components.Add(new("插件配置", Path.Combine(sourceRoot, "pluginConfigs"), paths.PluginConfigurationsDirectory, true));
        if (options.DalamudConfiguration)
            components.Add(new("Dalamud 配置", Path.Combine(sourceRoot, "dalamudConfig.json"), paths.DalamudConfigurationPath, false));
        if (options.Assets)
            components.Add(new("Assets", FindAssetSource(sourceRoot), paths.ResolvePayloadLayout(configuration).AssetDirectory, true));
        if (options.Runtime)
            components.Add(new("Runtime", Path.Combine(sourceRoot, "runtime"), paths.ResolvePayloadLayout(configuration).RuntimeDirectory, true));
        if (options.Payload)
            components.Add(new("Payload", FindStablePayloadSource(sourceRoot), paths.ResolvePayloadLayout(configuration).PayloadDirectory, true));

        if (components.Count == 0)
        {
            logger.Error("没有选择导入内容。请指定 --plugins、--plugin-configs、--dalamud-config、--assets、--runtime、--payload 或 --all。");
            return 2;
        }

        var failed = false;
        foreach (var component in components)
        {
            if (string.IsNullOrWhiteSpace(component.Source) ||
                (component.IsDirectory ? !Directory.Exists(component.Source) : !File.Exists(component.Source)))
            {
                logger.Error($"找不到{component.Name}源：{component.Source ?? "未找到合适版本"}");
                failed = true;
                continue;
            }

            var summary = component.IsDirectory
                              ? CopyDirectory(component.Source, component.Destination, options.Overwrite, options.DryRun)
                              : CopyFile(component.Source, component.Destination, options.Overwrite, options.DryRun);
            var action = options.DryRun ? "预演" : "导入";
            logger.Info(
                $"{component.Name}{action}完成：复制 {summary.Copied}，跳过已有 {summary.Skipped}，跳过重解析点 {summary.ReparsePointsSkipped}。" +
                $" 来源={component.Source} 目标={component.Destination}");
        }

        return failed ? 3 : 0;
    }

    private static string? FindAssetSource(string sourceRoot)
    {
        var assetsRoot = Path.Combine(sourceRoot, "dalamudAssets");
        if (!Directory.Exists(assetsRoot))
            return null;

        var dev = Path.Combine(assetsRoot, "dev");
        if (File.Exists(Path.Combine(dev, "UIRes", "bannedplugin.json")))
            return dev;

        return Directory.GetDirectories(assetsRoot)
            .Where(path => File.Exists(Path.Combine(path, "UIRes", "bannedplugin.json")))
            .OrderByDescending(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static string? FindStablePayloadSource(string sourceRoot)
    {
        var hooksRoot = Path.Combine(sourceRoot, "addon", "Hooks");
        if (!Directory.Exists(hooksRoot))
            return null;

        return Directory.GetDirectories(hooksRoot)
            .Where(path => !string.Equals(Path.GetFileName(path), "dev", StringComparison.OrdinalIgnoreCase))
            .Where(path => File.Exists(Path.Combine(path, "Dalamud.Injector.exe")))
            .Select(path => new { Path = path, Version = ParseVersion(Path.GetFileName(path)) })
            .OrderByDescending(static candidate => candidate.Version)
            .ThenByDescending(static candidate => candidate.Path, StringComparer.OrdinalIgnoreCase)
            .Select(static candidate => candidate.Path)
            .FirstOrDefault();
    }

    private static Version ParseVersion(string value) =>
        Version.TryParse(value, out var version) ? version : new Version(0, 0);

    private static CopySummary CopyDirectory(string source, string destination, bool overwrite, bool dryRun)
    {
        var sourceRoot = Path.GetFullPath(source);
        var destinationRoot = Path.GetFullPath(destination);
        var copied = 0;
        var skipped = 0;
        var reparsePointsSkipped = 0;

        if (!dryRun)
            Directory.CreateDirectory(destinationRoot);

        var pending = new Stack<string>();
        pending.Push(sourceRoot);

        while (pending.TryPop(out var current))
        {
            foreach (var directory in Directory.EnumerateDirectories(current))
            {
                if (HasReparsePoint(directory))
                {
                    reparsePointsSkipped++;
                    continue;
                }

                pending.Push(directory);
            }

            foreach (var file in Directory.EnumerateFiles(current))
            {
                if (HasReparsePoint(file))
                {
                    reparsePointsSkipped++;
                    continue;
                }

                var relativePath = Path.GetRelativePath(sourceRoot, file);
                var destinationFile = GetSafeDestination(destinationRoot, relativePath);
                var result = CopyOneFile(file, destinationFile, overwrite, dryRun);
                copied += result.Copied;
                skipped += result.Skipped;
            }
        }

        return new CopySummary(copied, skipped, reparsePointsSkipped);
    }

    private static CopySummary CopyFile(string source, string destination, bool overwrite, bool dryRun) =>
        CopyOneFile(Path.GetFullPath(source), Path.GetFullPath(destination), overwrite, dryRun);

    private static CopySummary CopyOneFile(string source, string destination, bool overwrite, bool dryRun)
    {
        if (File.Exists(destination) && !overwrite)
            return new CopySummary(0, 1, 0);

        if (!dryRun)
        {
            var destinationDirectory = Path.GetDirectoryName(destination)
                                       ?? throw new InvalidOperationException($"目标文件没有父目录：{destination}");
            Directory.CreateDirectory(destinationDirectory);
            File.Copy(source, destination, overwrite);
        }

        return new CopySummary(1, 0, 0);
    }

    private static string GetSafeDestination(string destinationRoot, string relativePath)
    {
        var destination = Path.GetFullPath(Path.Combine(destinationRoot, relativePath));
        var rootWithSeparator = destinationRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                                Path.DirectorySeparatorChar;
        if (!destination.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"导入路径越界：{relativePath}");

        return destination;
    }

    private static bool HasReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed record ImportComponent(string Name, string? Source, string Destination, bool IsDirectory);
}

internal sealed record ImportOptions(
    string? SourceRoot,
    bool Plugins,
    bool PluginConfigurations,
    bool DalamudConfiguration,
    bool Assets,
    bool Runtime,
    bool Payload,
    bool Overwrite,
    bool DryRun);

internal sealed record CopySummary(int Copied, int Skipped, int ReparsePointsSkipped);

